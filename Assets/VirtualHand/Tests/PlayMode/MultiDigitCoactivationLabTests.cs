// Task-owned GLM-H17-139 PlayMode acceptance: the multi-digit
// coactivation lab scores 2-3 operator-selected target digits on ACTUAL
// Elena bones, requires simultaneous validity within the onset window,
// measures and penalizes NON-TARGET angular leakage, and gates every
// sample on the authorized router's read-only snapshot (typed MANUAL,
// strictly advancing epoch) with the lab's own receipt clock. Negatives
// (all fail closed): a stuck target digit, wrong-side frames, command-
// only motion, whole-hand fist leakage, duplicate/unobservable samples
// and unknown configurations. Software simulation only — no patient
// measurement.
using System.Collections;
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
        }

        HandJointLab _lab;
        MultiDigitCoactivationLab _co;
        GameObject _root;
        HandInputRouter _router;
        VirtualHandHost _host;
        AuthorizedHandInputGrant _grant;
        long _revision;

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
            _lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            _lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();
            _co = _root.AddComponent<MultiDigitCoactivationLab>();
            _co.lab = _lab;
            _lab.Bind();
            yield return WireAuthorizedIngress();
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        IEnumerator WireAuthorizedIngress()
        {
            // the router lives on its OWN node with the dummies as its
            // direct children — EnsureDrivers must never scan (and
            // claim) the Elena rig drivers on the lab root
            var ingressGo = _root.transform.Find("AuthorizedIngress");
            if (ingressGo == null)
            {
                ingressGo = new GameObject("AuthorizedIngress").transform;
                ingressGo.SetParent(_root.transform, false);
                var dl = new GameObject("DummyDriver_L");
                dl.transform.SetParent(ingressGo, false);
                dl.AddComponent<HandRigDriver>().SetMirrored(true);
                var dr = new GameObject("DummyDriver_R");
                dr.transform.SetParent(ingressGo, false);
                dr.AddComponent<HandRigDriver>();
                _router =
                    ingressGo.gameObject.AddComponent<HandInputRouter>();
            }
            _host = ingressGo.GetComponent<VirtualHandHost>()
                    ?? ingressGo.gameObject.AddComponent<VirtualHandHost>();
            _host.inputRouter = _router;
            _co.authorizedRouter = _router;
            yield return null;
            Assert.IsTrue(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "coact-test.manual",
                out _grant, out var decision),
                "the MANUAL grant issues (refusal: " + decision.Refusal +
                " " + decision.Detail + ")");
        }

        /// <summary>MEASURED target: command the finger, read the REAL
        /// per-channel deltas, restore neutral, return the deltas as the
        /// hold target (never a command-ratio assumption).</summary>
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

        bool Admit()
        {
            // strictly ADVANCING epoch (the lab's epoch gate refuses
            // stale/replayed lanes); the revision advances with it.
            // r2: the frame CARRIES the lab's current controls — a
            // zero-controls frame would be routed onto the claimed rig
            // and overwrite HandJointLab's commands every tick.
            _revision++;
            var controls = new float[20];
            for (int c = 0; c < 20; c++)
                controls[c] = _lab.GetControl(HandSide.Right, c);
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "coact-test.manual", _revision, _revision,
                Time.realtimeSinceStartupAsDouble, controls);
            return _host.TrySubmitAuthorizedInput(_grant, in frame,
                out var d) && d.Accepted;
        }

        bool Observe(double t)
        {
            return Admit() && _co.ObserveActual(t);
        }

        [UnityTest]
        public IEnumerator TwoTargets_ReachSimultaneously_Completes()
        {
            // index + middle to a half-curl target: both reach inside
            // the tolerance in the same onset window and dwell accrues
            // r1: MEASURED targets — command a half curl, read the REAL
            // per-channel deltas and use those as the targets (the rig's
            // per-joint scaling makes fixed-degree targets unreliable)
            var idxTarget = MeasureTargetDeg(3);
            var midTarget = MeasureTargetDeg(6);
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { idxTarget, midTarget },
                8f, 0.04f, 5f), "configure refuses: " + _co.LastRefusal);
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 8, 0.5f));

            double t = 100.0;
            Assert.IsTrue(Observe(t), "observe refuses: " +
                _co.LastRefusal);
            // r1: the dwell accrues on the lab's RECEIPT clock — real
            // elapsed waits between admitted frames build real dwell
            for (int i = 0; i < 3; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                t += 0.01;
                Assert.IsTrue(Observe(t),
                    "observe refuses: " + _co.LastRefusal);
            }
            var report = _co.EvaluateCoactivation();
            Debug.Log("[r1-diag] achieved=" + report.Achieved +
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
        }

        [UnityTest]
        public IEnumerator StuckTarget_FailsEvenIfOthersReach()
        {
            // index reaches; middle NEVER moves — the stuck target must
            // block achievement (a mean response cannot mask it)
            var tgtA = MeasureTargetDeg(3);  // index
            var tgtB = MeasureTargetDeg(6);  // middle
            // the neutral capture in Configure must see the SETTLED
            // neutral, not a finger still returning from the measurement
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { tgtA, tgtB },
                8f, 0.02f, 5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            double t = 200.0;
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(Observe(t),
                    "observe refuses: " + _co.LastRefusal);
                t += 0.01;
                yield return null;
            }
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
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f));
            foreach (var ch in new[] { 3, 4, 5, 6, 7, 8, 9, 10, 11, 12,
                13, 14 })
                Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, ch,
                    0.5f), "the fist command accepts");

            double t = 300.0;
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(Observe(t),
                    "observe refuses: " + _co.LastRefusal);
                t += 0.01;
                yield return null;
            }
            var report = _co.EvaluateCoactivation();
            Assert.IsTrue(report.Penalized,
                "the whole-hand fist is flagged as non-target leakage");
            Assert.Greater(report.NonTargetLeakageDeg,
                _co.nonTargetLeakageToleranceDeg,
                "the measured leakage exceeds the tolerance");
            Assert.IsFalse(report.Achieved,
                "whole-hand synergy cannot fake a coactivation pass");
            yield return null;
        }

        [UnityTest]
        public IEnumerator WrongSideFrame_CannotScore()
        {
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f));
            // only LEFT-side motion
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 5, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 6, 0.5f));

            double t = 400.0;
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(Observe(t));
                t += 0.01;
                yield return null;
            }
            var report = _co.EvaluateCoactivation();
            Assert.IsFalse(report.Achieved,
                "left-hand motion is not right-side coactivation data");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "no dwell for the wrong-side motion");
        }

        [UnityTest]
        public IEnumerator DuplicateObservation_TypedRefusal()
        {
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f));
            Assert.IsTrue(Observe(500.0));
            // a second observation with NO fresh authorized frame and a
            // non-advancing receipt ledger refuses typed
            Assert.IsFalse(_co.ObserveActual(500.01),
                "an observation without a fresh frame refuses");
            StringAssert.Contains("refused", _co.LastRefusal);
            yield return null;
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
            // r2 (review 2026-12-08-1450): the r1 bug — an out-of-band
            // sample cleared _lastDwellReceipt but kept the drift
            // counters, so the next in-band sample added receipt-0 and
            // the dwell was satisfied INSTANTLY. Now the whole
            // contiguous state resets: the re-entry window OPENS fresh
            // and no completion can happen on the re-entry sample.
            var tgtA = MeasureTargetDeg(3);  // index
            var tgtB = MeasureTargetDeg(6);  // middle
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { tgtA, tgtB },
                8f, 0.5f, 5f));
            // BOTH targets reach (partial bend cycles 0.3 keep the
            // fingers near the band without a full fist)
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 8, 0.5f));
            double t = 100.0;
            Assert.IsTrue(Observe(t));
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.IsTrue(Observe(t += 0.01));
            var midReport = _co.EvaluateCoactivation();
            Assert.Greater(midReport.ValidDwellSeconds, 0f,
                "the contiguous dwell accrued before the dropout");

            // DROPOUT: release BOTH targets far out of the band
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 8, 0f));
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.IsTrue(Observe(t += 0.01),
                "the dropout sample is a valid observation");
            Assert.AreEqual(0f, _co.EvaluateCoactivation().ValidDwellSeconds,
                1e-6, "the dropout cleared the entire contiguous dwell");

            // RE-ENTRY: both targets back in band — the window OPENS
            // fresh (no receipt-0 jump, no instant completion)
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 8, 0.5f));
            yield return new WaitForSecondsRealtime(0.05f);
            Assert.IsTrue(Observe(t += 0.01),
                "the re-entry sample observes");
            var report = _co.EvaluateCoactivation();
            Assert.IsFalse(report.Achieved,
                "the re-entry sample cannot instantly complete the hold");
            Assert.LessOrEqual(report.ValidDwellSeconds, 0.06f,
                "only the fresh contiguous window's dwell is credited");
            yield return null;
        }

        [UnityTest]
        public IEnumerator StuckThenRecovery_CanComplete()
        {
            // r2: the Stuck verdict re-arms when the digit later actually
            // moves. Structure mirrors the passing TwoTargets test:
            // measured targets, index leads alone (middle stuck), then
            // middle joins and the pair completes on fresh samples.
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { MeasureTargetDeg(3), MeasureTargetDeg(6) },
                8f, 0.02f, 5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            // PHASE 1: index moves, middle stuck
            double t = 600.0;
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(Observe(t));
                t += 0.01;
                yield return null;
            }
            Assert.IsTrue(_co.EvaluateCoactivation().Targets[1].Stuck,
                "the immobile middle is flagged stuck");

            // r2 diag: prove the middle bones read non-neutral AFTER the
            // command (sanity for the re-arm path)
            var midReading = _lab.ReadDrivenJoint(HandSide.Right, 6);
            Debug.Log("[r2-diag] midDelta=" +
                midReading.DeltaDeg.ToString("0.00") +
                " valid=" + midReading.Valid);

            // PHASE 2: middle joins (recovery) — index stays at pose
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 8, 0.5f));
            var immediate = _lab.ReadDrivenJoint(HandSide.Right, 6);
            Debug.Log("[r2-diag] immediate-after-set midDelta=" +
                immediate.DeltaDeg.ToString("0.00") +
                " getFlex=" + _lab.GetFlexionControl(HandSide.Right, 6)
                .ToString("0.00"));

            // PHASE 3: both in band — the contiguous window opens fresh
            // and real receipt-clock waits accrue the dwell
            bool achieved = false;
            // the composer lerps ~0.08/tick (~75 ticks to converge) —
            // give the middle digit real frames to reach its target
            for (int i = 0; i < 150 && !achieved; i++)
            {
                Assert.IsTrue(Observe(t),
                    "observe refuses (r: " + _co.LastRefusal + ")");
                if (i < 5)
                    Debug.Log("[r2-diag] loop i=" + i +
                        " midDelta=" + _lab.ReadDrivenJoint(
                            HandSide.Right, 6).DeltaDeg.ToString("0.00") +
                        " getFlex=" + _lab.GetFlexionControl(
                            HandSide.Right, 6).ToString("0.00") +
                        " refusal=" + _co.LastRefusal);
                t += 0.01;
                achieved = _co.EvaluateCoactivation().Achieved;
                yield return null;
            }
            var report = _co.EvaluateCoactivation();
            Assert.IsFalse(report.Targets[1].Stuck,
                "the stuck flag re-armed when the digit moved");
            Debug.Log("[r2-diag] post-recovery midDelta=" +
                _lab.ReadDrivenJoint(HandSide.Right, 6).DeltaDeg
                .ToString("0.00"));
            Assert.IsTrue(achieved,
                "the recovered pair completes on its own fresh samples");
            yield return null;
        }

        [UnityTest]
        public IEnumerator SavedScene_Operates_AuthorizedFrames()
        {
            // the SAVED scene wires the authorized ingress and can
            // operate a real two-digit coactivation through its own
            // configured lab
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("MultiDigitCoactivationLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var co = rootGo.GetComponent<MultiDigitCoactivationLab>();
            Assert.IsNotNull(co);
            Assert.IsNotNull(co.authorizedRouter,
                "the saved scene wires the authorized router");
            var sceneHost = rootGo.transform.Find("AuthorizedIngress")
                ?.GetComponent<VirtualHandHost>();
            Assert.IsNotNull(sceneHost,
                "the saved scene wires the authorized host");
            if (!co.lab.IsBound) co.lab.Bind();
            Assert.IsTrue(co.lab.IsBound, "the saved lab binds both rigs");

            Assert.IsTrue(co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f));
            foreach (var ch in new[] { 3, 4, 5, 6, 7, 8 })
                Assert.IsTrue(co.lab.SetFlexionControl(HandSide.Right, ch,
                    0.5f));

            // the scene host signs its OWN grant (fresh object domain
            // after the scene load) and admits frames on it
            Assert.IsTrue(sceneHost.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "coact-test.scene",
                out var sceneGrant, out var gd),
                "the scene grant issues");
            double t = 700.0;
            bool observed = false;
            for (int i = 0; i < 8 && !observed; i++)
            {
                _revision++;
                var frame = new AuthorizedHandInputFrame(
                    SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                    "coact-test.scene", _revision, _revision,
                    Time.realtimeSinceStartupAsDouble, new float[20]);
                Assert.IsTrue(sceneHost.TrySubmitAuthorizedInput(
                    sceneGrant, in frame, out var d) && d.Accepted,
                    "the frame admits (refusal: " + d.Refusal + ")");
                observed = co.ObserveActual(t);
                t += 0.01;
                yield return null;
            }
            Assert.IsTrue(observed,
                "the saved scene samples through the authorized lane (r: " +
                co.LastRefusal + ")");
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
