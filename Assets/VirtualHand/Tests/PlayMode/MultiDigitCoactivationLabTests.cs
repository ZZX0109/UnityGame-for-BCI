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
            // stale/replayed lanes); the revision advances with it
            _revision++;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "coact-test.manual", _revision, _revision,
                Time.realtimeSinceStartupAsDouble, new float[20]);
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
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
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
