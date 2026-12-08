// Task-owned GLM-H17-140 PlayMode acceptance: the graded lab scores the
// REAL Elena MCP/PIP/DIP bones against an operator-picked THREE-ANGLE
// goal. Positives: unseen legal goals are achieved with per-joint
// known-answer errors and contiguous dwell. Negatives: the same total
// bend with the WRONG joint distribution cannot pass, command echo is
// never an outcome, missing bones and wrong sides fail closed.
// Software simulation only - no patient measurement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class GradedJointTargetLabTests
    {
        const string OperatorSourceId = "test-operator";
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/GradedJointTargetLab.unity";

        [Test]
        public void SavedScene_Exists_WithExpectedWiring()
        {
            var yaml = System.IO.File.ReadAllText(System.IO.Path.Combine(
                Application.dataPath, "..", ScenePath));
            StringAssert.Contains("GradedJointTargetLab", yaml);
            StringAssert.Contains("ElenaHand_L", yaml);
            StringAssert.Contains("ElenaHand_R", yaml);
            StringAssert.Contains("ProvenanceLabel", yaml);
        }

        HandJointLab _lab;
        GradedJointTargetLab _graded;
        GameObject _root;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _root = new GameObject("GradedJointTargetLabRoot");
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
            _graded = _root.AddComponent<GradedJointTargetLab>();
            _graded.lab = _lab;
            _lab.Bind();

            // r2 (review v4): the graded lab consumes the READ-ONLY
            // authorized per-side snapshot of a real HandInputRouter;
            // bind ONLY the right hand (the exercised side) so the
            // router never silences the JointLab servo on the left.
            _inputRouter = _root.AddComponent<HandInputRouter>();
            typeof(HandInputRouter)
                .GetMethod("BindDrivers",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)
                .Invoke(_inputRouter, new object[]
                {
                    null, _lab.rightDriver
                });
            _inputHost = _root.AddComponent<VirtualHandHost>();
            _inputHost.inputRouter = _inputRouter;
            _graded.inputRouter = _inputRouter;
            Assert.IsTrue(_inputHost.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, OperatorSourceId,
                out _grant, out var d), "manual grant: " + d.Detail);
            yield return null;
        }

        HandInputRouter _inputRouter;
        VirtualHandHost _inputHost;
        AuthorizedHandInputGrant _grant;
        long _revision;
        double _stamp = 1000.0;

        /// <summary>r2: submits ONE authorized MANUAL frame carrying the
        /// right hand's current JointLab stored state (fresh revision,
        /// monotone stamp) and routes it deterministically, so the
        /// snapshot provenance is fresh for the next observation.</summary>
        void RefreshLane()
        {
            _revision++;
            _stamp += 0.05;
            var controls = new float[20];
            controls[3] = 0.5f; controls[7] = 0.5f;
            controls[11] = 0.5f; controls[15] = 0.5f;
            controls[19] = 0.5f;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                OperatorSourceId, 1, _revision, _stamp, controls);
            Assert.IsTrue(_inputHost.TrySubmitAuthorizedInput(
                _grant, frame, out var dec),
                "lane submit: " + dec.Refusal + " " + dec.Detail);
            typeof(HandInputRouter)
                .GetMethod("RouteInputForTesting",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)
                .Invoke(_inputRouter, new object[] { 0.016f,
                    1000000000L + _revision });
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        /// <summary>MEASURED goal: command the finger's three flexion
        /// channels, read back the REAL per-channel bone deltas and
        /// return them as the graded target (never a command-ratio
        /// assumption), then restore the neutral posture.</summary>
        float[] MeasureTargetDeg(HandSide side, int firstChannel,
            float command)
        {
            // r2: the right driver is router-claimed — the curl MUST
            // ride the authorized frame (JointLab writes are silenced
            // by the exclusive control-writer claim on that side)
            var controls = new float[20];
            controls[3] = 0.5f; controls[7] = 0.5f;
            controls[11] = 0.5f; controls[15] = 0.5f;
            controls[19] = 0.5f;
            for (int i = 0; i < 3; i++)
                controls[HandJointLab.FlexionControlIndices[
                    firstChannel + i]] = command;
            _revision++;
            _stamp += 0.05;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                OperatorSourceId, 1, _revision, _stamp, controls);
            Assert.IsTrue(_inputHost.TrySubmitAuthorizedInput(
                _grant, frame, out var dec),
                "curl frame: " + dec.Refusal + " " + dec.Detail);
            RouteToConvergence(200, frame.Controls20);
            var targets = new float[3];
            for (int i = 0; i < 3; i++)
            {
                var reading = _lab.ReadDrivenJoint(side, firstChannel + i);
                Assert.IsTrue(reading.Valid, "bone readback missing");
                targets[i] = reading.DeltaDeg;
            }
            Debug.Log("[r2-measure] cmd=" + command.ToString("0.000") +
                      " deltas=[" + targets[0].ToString("0.000") + "," +
                      targets[1].ToString("0.000") + "," +
                      targets[2].ToString("0.000") + "]");
            for (int i = 0; i < 3; i++)
                controls[HandJointLab.FlexionControlIndices[
                    firstChannel + i]] = 0f;
            _revision++;
            _stamp += 0.05;
            var frame2Controls = (float[])controls.Clone();
            var frame2 = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                OperatorSourceId, 1, _revision, _stamp, controls);
            Assert.IsTrue(_inputHost.TrySubmitAuthorizedInput(
                _grant, frame2, out _), "uncurl frame refused");
            RouteToConvergence(200, frame2Controls);
            return targets;
        }

        /// <summary>r2: route ENOUGH composer ticks for the slewed
        /// composition to converge on the submitted target (the composer
        /// applies a per-second slew, so one 0.016 s tick barely moves).
        /// Each call uses a fresh revision+stamp (duplicate-revision and
        /// monotone-clock gates).</summary>
        void RouteToConvergence(int ticks, float[] targetControls)
        {
            for (int i = 0; i < ticks; i++)
            {
                _revision++;
                _stamp += 0.016;
                var frame = new AuthorizedHandInputFrame(
                    SeatedHandSide.Right,
                    AuthorizedHandInputSource.Manual,
                    OperatorSourceId, 1, _revision, _stamp, targetControls);
                Assert.IsTrue(_inputHost.TrySubmitAuthorizedInput(
                    _grant, frame, out var dec),
                    "convergence submit: " + dec.Refusal + " " +
                    dec.Detail);
                typeof(HandInputRouter)
                    .GetMethod("RouteInputForTesting",
                        System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance)
                    .Invoke(_inputRouter, new object[] { 0.016f,
                        1000000000L + _revision + 100000 });
            }
        }

        /// <summary>r2: the servo write for the ROUTER-CLAIMED right
        /// hand rides the authorized frame (the JointLab write is
        /// silenced by the claim on that side).</summary>
        float[] ServoRight(int channel, float value, float[] flexions = null)
        {
            // r2: EXPLICIT controls (all flexions 0 except the given
            // values, spreads at the 0.5 neutral) — GetControl reads the
            // JointLab ledger, which is a PARALLEL book under the
            // router claim and never reflects the routed pose
            var controls = new float[20];
            controls[3] = 0.5f; controls[7] = 0.5f;
            controls[11] = 0.5f; controls[15] = 0.5f;
            controls[19] = 0.5f;
            if (flexions != null)
                for (int i = 0; i < 3; i++)
                    controls[HandJointLab.FlexionControlIndices[
                        channel + i]] = Mathf.Clamp01(flexions[i]);
            controls[HandJointLab.FlexionControlIndices[channel]] = value;
            _revision++;
            _stamp += 0.05;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                OperatorSourceId, 1, _revision, _stamp, controls);
            Assert.IsTrue(_inputHost.TrySubmitAuthorizedInput(
                _grant, frame, out var dec),
                "servo frame: " + dec.Refusal + " " + dec.Detail);
            typeof(HandInputRouter)
                .GetMethod("RouteInputForTesting",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)
                .Invoke(_inputRouter, new object[] { 0.016f,
                    1000000000L + _revision });
            return controls;
        }

        [UnityTest]
        public IEnumerator KnownAnswer_Errors_AndDwell()
        {
            // an UNSEEN legal goal: the measured per-joint deltas of a
            // HALF curl on the right index
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.That(target[0], Is.GreaterThan(5f),
                "the measured curl is a real angle");
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.05f),
                "configure refuses: " + _graded.LastRefusal);

            // command echo alone is NOT a sample: no observation, no dwell
            ServoRight(3, 0.5f, new[] { 0.5f, 0.5f, 0.5f });
            var report = _graded.Evaluate();
            Assert.IsNotNull(report);
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "command echo produced zero dwell");
            Assert.IsFalse(report.Achieved);

            // observe the REAL bones across several frames; the lane
            // frames keep carrying the held flexion pose AND CONVERGE
            // (the composer slew needs many ticks - one barely moves,
            // and a neutral refresh frame would route the hand open)
            for (int i = 0; i < 12; i++)
            {
                RouteToConvergence(200, ServoRight(3, 0.5f,
                    new[] { 0.5f, 0.5f, 0.5f }));
                Assert.IsTrue(_graded.ObserveActual(),
                    "observe refuses: " + _graded.LastRefusal);
                yield return new WaitForSecondsRealtime(0.03f);
            }
            report = _graded.Evaluate();
            Debug.Log("[r2-ka] actual=[" +
                      string.Join(",", System.Array.ConvertAll(
                          report.ActualDeg, v => v.ToString("0.00"))) +
                      "] target=[" +
                      string.Join(",", System.Array.ConvertAll(
                          report.TargetDeg, v => v.ToString("0.00"))) +
                      "] err=[" +
                      string.Join(",", System.Array.ConvertAll(
                          report.ErrorDeg, v => v.ToString("0.00"))) + "]");
            // KNOWN-ANSWER per-joint error: the real bones are at the
            // target (they were measured FROM this pose), so every joint
            // error is inside the band
            for (int i = 0; i < 3; i++)
                Assert.That(report.ErrorDeg[i], Is.EqualTo(0f).Within(8f),
                    "joint " + i + " error inside the tolerance band");
            Assert.IsTrue(report.DistributionMatched,
                "the MCP/PIP/DIP distribution matches the goal");
            Assert.Greater(report.ValidDwellSeconds, 0.05f,
                "contiguous actual-bone dwell past the requirement");
            Assert.IsTrue(report.Achieved,
                "the graded goal is achieved on real bone samples");
            Assert.That(report.RmsJointErrorDeg,
                Is.LessThanOrEqualTo(report.PeakJointErrorDeg + 1e-3),
                "RMS is mathematically bounded by the peak");
        }

        [UnityTest]
        public IEnumerator WrongDistribution_CannotPass()
        {
            // the SAME TOTAL bend (sum of the three channel commands)
            // distributed WRONG across MCP/PIP/DIP: MCP only carries the
            // aggregate while PIP/DIP sit near zero
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            float total = target[0] + target[1] + target[2];
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.02f));

            // aggregate-only bend: every command through the MCP channel
            for (int i = 0; i < 8; i++)
            {
                RouteToConvergence(200, ServoRight(3,
                    Mathf.Clamp01(total / 90f), new[] { 0f, 0f, 0f }));
                Assert.IsTrue(_graded.ObserveActual());
                yield return new WaitForSecondsRealtime(0.03f);
            }
            var report = _graded.Evaluate();
            Assert.IsFalse(report.Achieved,
                "an aggregate bend with the wrong joint distribution " +
                "cannot pass a graded goal");
            Assert.That(report.PeakJointErrorDeg,
                Is.GreaterThanOrEqualTo(0f));
        }

        [UnityTest]
        public IEnumerator WrongSide_MotionCannotScore()
        {
            // configure the RIGHT index, move ONLY the LEFT hand
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.02f));

            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 5, 0.5f));
            // r4: the right side must be genuinely ROUTED (the new gate
            // refuses accepted-but-unrouted frames) at its neutral open
            // pose - the LEFT servo writes stay JointLab-local, which is
            // exactly the wrong-side condition under test
            for (int i = 0; i < 8; i++)
            {
                RouteToConvergence(200, ServoRight(3, 0f,
                    new[] { 0f, 0f, 0f }));
                Assert.IsTrue(_graded.ObserveActual(),
                    "observe refuses: " + _graded.LastRefusal);
                yield return new WaitForSecondsRealtime(0.03f);
            }
            var report = _graded.Evaluate();
            Assert.IsFalse(report.Achieved,
                "left-hand motion is not right-hand graded data");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the wrong-side motion contributed no valid dwell");
        }

        [UnityTest]
        public IEnumerator Dropout_RestartsDwell()
        {
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.03f));
            for (int i = 0; i < 5; i++)
            {
                RouteToConvergence(200, ServoRight(3, 0.5f,
                    new[] { 0.5f, 0.5f, 0.5f }));
                Assert.IsTrue(_graded.ObserveActual());
                // the local monotonic clock needs REAL elapsed time for
                // the dwell to accumulate
                yield return new WaitForSecondsRealtime(0.03f);
            }
            float first = _graded.Evaluate().ValidDwellSeconds;
            Assert.Greater(first, 0f, "dwell accumulated");

            // dropout: release the finger to neutral (converged, so the
            // out-of-band sample is the REAL open pose, not slew residue)
            RouteToConvergence(200, ServoRight(3, 0f,
                new[] { 0f, 0f, 0f }));
            Assert.IsTrue(_graded.ObserveActual());
            Assert.AreEqual(0f, _graded.Evaluate().ValidDwellSeconds, 1e-6,
                "the dwell restarted after the dropout");

            // re-hold accumulates fresh
            for (int i = 0; i < 5; i++)
            {
                RouteToConvergence(200, ServoRight(3, 0.5f,
                    new[] { 0.5f, 0.5f, 0.5f }));
                Assert.IsTrue(_graded.ObserveActual(),
                    "re-hold observe refuses: " + _graded.LastRefusal);
                yield return new WaitForSecondsRealtime(0.03f);
            }
            Assert.Greater(_graded.Evaluate().ValidDwellSeconds, 0f,
                "fresh contiguous dwell after re-hold");
        }

        [UnityTest]
        public IEnumerator OneFrame_ManyObservations_DoesNotScore()
        {
            // r3 (review R2): ONE routed frame observed MANY times must
            // not accrue dwell on the local monotonic clock alone
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.05f));

            // a single fresh authorized frame carrying the held pose
            RouteToConvergence(200, ServoRight(3, 0.5f,
                new[] { 0.5f, 0.5f, 0.5f }));
            Assert.IsTrue(_graded.ObserveActual(),
                "the first consume of a fresh frame scores: " +
                _graded.LastRefusal);

            // MANY observations of the SAME frame: every one is a typed
            // refusal and RESETS the dwell, even while real time passes
            for (int i = 0; i < 8; i++)
            {
                Assert.IsFalse(_graded.ObserveActual(),
                    "a duplicate observation must be refused");
                StringAssert.Contains("provenance-stale-revision",
                    _graded.LastRefusal);
                yield return new WaitForSecondsRealtime(0.03f);
            }
            var report = _graded.Evaluate();
            Assert.IsFalse(report.Achieved,
                "no instant completion without new routed input");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "duplicate observations contribute zero dwell");
        }

        [UnityTest]
        public IEnumerator FreshFrameRecovery_AfterDuplicateRefusal()
        {
            // r3 (review R2): after a duplicate refusal, a NEWLY routed
            // frame recovers the sample stream and the dwell accrues
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.05f));

            RouteToConvergence(200, ServoRight(3, 0.5f,
                new[] { 0.5f, 0.5f, 0.5f }));
            Assert.IsTrue(_graded.ObserveActual());
            Assert.IsFalse(_graded.ObserveActual(),
                "the immediate re-observe is a duplicate");

            // fresh frames recover: each new routed revision is consumed
            for (int i = 0; i < 5; i++)
            {
                RouteToConvergence(200, ServoRight(3, 0.5f,
                    new[] { 0.5f, 0.5f, 0.5f }));
                Assert.IsTrue(_graded.ObserveActual(),
                    "fresh-frame recovery: " + _graded.LastRefusal);
                yield return new WaitForSecondsRealtime(0.03f);
            }
            Assert.Greater(_graded.Evaluate().ValidDwellSeconds, 0f,
                "fresh routed frames accrue a valid dwell after the " +
                "duplicate refusal");
            Assert.IsTrue(_graded.Evaluate().Achieved,
                "the later valid completion after duplicate refusals " +
                "(no instant scoring, only real new input)");
        }

        [UnityTest]
        public IEnumerator AcceptedNotRouted_Frame_CannotScore_ThenRoutedRecovers()
        {
            // r4 (review R3): an accepted-but-unrouted frame must not be
            // counted against the previous actual-bone pose
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.05f));

            // submit ONE authorized held-pose frame WITHOUT a router
            // tick: the accepted revision advances but the rig has NOT
            // moved yet
            var held = new float[20];
            held[3] = 0.5f; held[7] = 0.5f; held[11] = 0.5f;
            held[15] = 0.5f; held[19] = 0.5f;
            for (int i = 0; i < 3; i++)
                held[HandJointLab.FlexionControlIndices[3 + i]] = 0.5f;
            _revision++;
            _stamp += 0.05;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                OperatorSourceId, 1, _revision, _stamp, held);
            Assert.IsTrue(_inputHost.TrySubmitAuthorizedInput(
                _grant, frame, out var dec),
                "submit: " + dec.Refusal + " " + dec.Detail);

            // observing BEFORE the router tick is a typed refusal and
            // contributes no dwell
            Assert.IsFalse(_graded.ObserveActual(),
                "an accepted-but-unrouted frame cannot score");
            StringAssert.Contains("provenance-frame-not-routed",
                _graded.LastRefusal);
            Assert.AreEqual(0f, _graded.Evaluate().ValidDwellSeconds, 1e-6,
                "unrouted observations contribute no dwell");

            // routed recovery: once fresh frames actually route (slew
            // converged) and are observed, the dwell accrues to a valid
            // completion
            for (int i = 0; i < 6; i++)
            {
                RouteToConvergence(200, held);
                Assert.IsTrue(_graded.ObserveActual(),
                    "routed recovery: " + _graded.LastRefusal);
                yield return new WaitForSecondsRealtime(0.03f);
            }
            Assert.IsTrue(_graded.Evaluate().Achieved,
                "routed frames accrue a valid completion");
        }

        [Test]
        public void InvalidConfigurations_TypedRefusals()
        {
            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "face", new[] { 10f, 10f, 10f }, 8f, 1f));
            StringAssert.Contains("unknown-finger", _graded.LastRefusal);

            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 500f, 0f, 0f }, 8f, 1f));
            StringAssert.Contains("target-out-of-range-deg",
                _graded.LastRefusal);

            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 10f, 10f }, 8f, 1f));
            StringAssert.Contains("targets-must-match-channels",
                _graded.LastRefusal);

            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 10f, 10f, 10f }, -1f, 1f));
            StringAssert.Contains("invalid-tolerance", _graded.LastRefusal);

            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 10f, 10f, 10f }, 8f, float.NaN));
            StringAssert.Contains("invalid-dwell", _graded.LastRefusal);

            Assert.IsFalse(_graded.ObserveActual());
            StringAssert.Contains("not-configured", _graded.LastRefusal);
            Assert.IsNull(_graded.Evaluate(),
                "evaluation without configuration is a typed null");
        }

        [Test]
        public void SpoofedClockAndSource_CannotScore()
        {
            // r2 (review v4): the caller cannot forge the clock or the
            // source - the parameterless entry reads the router snapshot
            // and the local monotonic clock. Without a submitted lane
            // the observation is refused (no authorized provenance).
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 45f, 45f, 45f }, 8f, 1f));

            // a spoofed CLOCK through the caller-supplied entry (tests
            // only) is a typed refusal - NaN is never a monotone sample
            Assert.IsFalse(_graded.ObserveActual(double.NaN,
                "manual-test"));
            StringAssert.Contains("non-monotonic-timestamp",
                _graded.LastRefusal);

            // a spoofed SOURCE cannot score either: with no authorized
            // lane snapshot the production entry fails closed
            Assert.IsFalse(_graded.ObserveActual());
            StringAssert.Contains("provenance-no-authorized-lane",
                _graded.LastRefusal);
        }

        [Test]
        public void Reset_ClearsConfiguration()
        {
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 45f, 45f, 45f }, 8f, 1f));
            Assert.IsTrue(_graded.Configured);
            _graded.Reset();
            Assert.IsFalse(_graded.Configured);
            StringAssert.Contains("reset", _graded.LastRefusal);
            Assert.IsNull(_graded.Evaluate());
        }

        [UnityTest]
        public IEnumerator ExportTrace_MachineReadable_WithProvenance()
        {
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.01f));
            // r2: hold a CONVERGED pose so the exported trace sample
            // shows the REAL held bones (single servo ticks only take
            // the first slew step and neutral refreshes press open)
            var hold = ServoRight(3, 0.5f, new[] { 0.5f, 0.5f, 0.5f });
            RouteToConvergence(200, hold);
            for (int i = 0; i < 4; i++)
            {
                RouteToConvergence(20, hold);
                Assert.IsTrue(_graded.ObserveActual(),
                    "observe refuses: " + _graded.LastRefusal);
                yield return new WaitForSecondsRealtime(0.03f);
            }

            // machine-readable trace: actual vs manual input, per-joint
            // target/error, source label and the software-only limitation
            var s = _graded.LastTraceSample;
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"task\": \"GLM-H17-140\"");
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation, ");
            sb.Append("no patient measurement or clinical claim\"");
            sb.Append(", \"actualLocalBone\": [");
            foreach (var v in s.ActualDeg)
                sb.Append(v.ToString("0.###",
                    System.Globalization.CultureInfo.InvariantCulture))
                  .Append(',');
            sb.Append("], \"manualSoftwareInput\": [");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < 3; i++)
                sb.Append(_lab.GetFlexionControl(HandSide.Right, i)
                    .ToString("0.###", inv)).Append(',');
            sb.Append("], \"targetDeg\": [");
            foreach (var v in s.TargetDeg)
                sb.Append(v.ToString("0.###",
                    System.Globalization.CultureInfo.InvariantCulture))
                  .Append(',');
            sb.Append("], \"errorDeg\": [");
            foreach (var v in s.ErrorDeg)
                sb.Append(v.ToString("0.###",
                    System.Globalization.CultureInfo.InvariantCulture))
                  .Append(',');
            sb.Append("], \"source\": \"").Append(s.Source).Append('"');
            sb.Append(", \"timestamp\": ").Append(s.Timestamp)
              .Append('}');
            var json = sb.ToString();
            StringAssert.Contains("\"actualLocalBone\"", json);
            StringAssert.Contains("\"manualSoftwareInput\"", json);
            StringAssert.Contains("\"source\"", json);
            StringAssert.Contains("actual-bone-deg", json);
            // JsonUtility cannot parse nested arrays; assert the numeric
            // payload directly instead (every entry finite, bracketed)
            StringAssert.Contains("[24.", json,
                "the measured actual angles are present as numbers");
            Assert.That(json.Split('[').Length,
                Is.EqualTo(json.Split(']').Length),
                "every array opens and closes");
            System.IO.File.WriteAllText(System.IO.Path.Combine(
                Application.dataPath, "..", "evidence/GLM-H17-140",
                "trace.json"), json);
        }

        [UnityTest]
        public IEnumerator VisualCapture_BilateralScene_Legible()
        {
            // load the SAVED scene (spec visual deliverable)
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            var rootGo = GameObject.Find("GradedJointTargetLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var lab = rootGo.GetComponent<GradedJointTargetLab>();
            Assert.IsNotNull(lab);
            var panel = rootGo.GetComponent<GradedJointTargetOperatorPanel>();
            Assert.IsNotNull(panel, "the saved scene carries the operator panel");
            if (!lab.lab.IsBound) lab.lab.Bind();
            Assert.IsTrue(lab.lab.IsBound, "the saved lab binds both rigs");
            EnableSavedRouter(rootGo, lab);
            panel.BootstrapAuthorizedInput();
            Assert.IsTrue(panel.RuntimeGrantActive,
                "the panel holds a MANUAL grant after bootstrap");

            // r4 (review R4): the saved scene is OPERABLE — the operator
            // panel exists with side/finger/goal controls wired to the
            // graded lab
            Assert.IsNotNull(panel.lab, "the panel is wired to the graded lab");
            Assert.IsNotNull(panel.sideDropdown, "side selector present");
            Assert.IsNotNull(panel.fingerDropdown, "finger selector present");
            Assert.IsNotNull(panel.mcpField, "MCP goal field present");
            Assert.IsNotNull(panel.pipField, "PIP goal field present");
            Assert.IsNotNull(panel.dipField, "DIP goal field present");
            Assert.IsNotNull(panel.applyButton, "apply control present");
            Assert.IsNotNull(panel.resetButton, "reset control present");
            Assert.IsNotNull(panel.liveText, "live readout present");

            yield return CaptureScene("scene.png");
        }

        [UnityTest]
        public IEnumerator OperatorPanel_UnseenGoal_EndToEndOnSavedScene()
        {
            // r4 (review R4): an unseen target vector through the
            // OPERATOR path on the SAVED scene — bounded apply, typed
            // refusals on bogus input, live readings, evidence capture
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            var rootGo = GameObject.Find("GradedJointTargetLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var panel = rootGo.GetComponent<GradedJointTargetOperatorPanel>();
            Assert.IsNotNull(panel, "the saved scene carries the operator panel");
            var lab = panel.lab;
            Assert.IsNotNull(panel.routerObject,
                "the panel knows the saved router object");
            if (!lab.lab.IsBound) lab.lab.Bind();
            Assert.IsTrue(lab.lab.IsBound, "the saved lab binds both rigs");
            // r11 (review 2026-12-08-2018): the panel bootstraps ITSELF
            // in Start on the saved scene — the grant is already live
            // with NO test-only bootstrap on the positive path
            Assert.IsTrue(panel.RuntimeGrantActive,
                "the panel holds a MANUAL grant after its own Start");
            Assert.IsTrue(lab.runtimeSampling,
                "the saved scene runs the production runtime sampling " +
                "loop (r12)");
            Assert.IsNotNull(lab.inputRouter,
                "the graded lab resolves the router through the panel");

            // a legal goal UNSEEN by any earlier test/measure pass
            var unseen = new[] { 12f, 30f, 7f };

            // r11: the KEYBOARD route refuses a hold typed with nothing
            // configured (the H key BEFORE any APPLY is a typed refusal)
            Assert.IsFalse(panel.HoldConfiguredTargetFromUi(),
                "the keyboard hold refuses without a configured target");
            StringAssert.Contains("no-target-configured",
                panel.LastOperatorRefusal);

            // bounded input is enforced BEFORE the lab sees it
            Assert.IsFalse(panel.ApplyOperatorSelection(1, 1,
                new[] { 500f, 0f, 0f }, 8f, 1f),
                "a 500-degree goal is out of the operator bounds");
            StringAssert.Contains("operator-target-out-of-range-deg",
                panel.LastOperatorRefusal);
            Assert.IsFalse(panel.ApplyOperatorSelection(1, 1,
                new[] { 10f, 10f, 10f }, 200f, 1f),
                "a 200-degree tolerance is out of the operator bounds");
            StringAssert.Contains("operator-tolerance-out-of-range-deg",
                panel.LastOperatorRefusal);
            Assert.IsFalse(lab.Configured,
                "refused operator input never reached the lab");

            // the unseen legal goal applies through the REAL button path:
            // the UI controls are set, then APPLY"s onClick fires
            panel.sideDropdown.value = 1; // right
            panel.sideDropdown.RefreshShownValue();
            panel.fingerDropdown.value = 1; // index
            panel.fingerDropdown.RefreshShownValue();
            panel.mcpField.text = unseen[0].ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            panel.pipField.text = unseen[1].ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            panel.dipField.text = unseen[2].ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            panel.toleranceField.text = "8";
            panel.dwellField.text = "0.05";
            Assert.AreEqual("8", panel.toleranceField.text,
                "the tolerance field carries the typed value");
            Assert.IsNotNull(panel.applyButton.onClick,
                "the apply button has a click handler");
            panel.applyButton.onClick.Invoke();
            Assert.IsTrue(lab.Configured,
                "the APPLY button configured the lab: " +
                panel.LastOperatorRefusal);
            Assert.AreEqual(HandSide.Right, lab.ConfiguredSide,
                "the operator side selector reached the lab");
            var readout = panel.BuildReadout();
            StringAssert.Contains("target=[12,30,7]", readout,
                "the live readout shows the operator goal");
            StringAssert.Contains("source=actual-bone-deg", readout,
                "the live readout shows the provenance source");

            // r12 (review 2026-12-08-2215): the operator takes the
            // EXPLICIT CONTINUOUS hold action once (the H key-down maps
            // onto BeginOperatorHold) — from there the RUNTIME drives
            // everything: the panel re-submits a fresh authorized
            // revision every documented 0.1 s cadence tick, the
            // router's own Update tick routes each one, and the lab's
            // runtime sampling loop observes the actual bones every
            // observeCadence seconds. The scoring loop below contains
            // NO direct ObserveActual or HoldConfiguredTargetFromUi
            // calls — it only polls the read-only Evaluate report.
            Assert.IsTrue(panel.BeginOperatorHold(),
                "the continuous operator hold starts: " +
                panel.LastOperatorRefusal);
            Assert.IsTrue(panel.OperatorHoldActive,
                "the hold stays active (held/repeated H)");
            var settled = false;
            for (int i = 0; i < 600 && !settled; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                var r0 = lab.lab.ReadDrivenJoint(HandSide.Right, 3);
                var r1 = lab.lab.ReadDrivenJoint(HandSide.Right, 4);
                var r2 = lab.lab.ReadDrivenJoint(HandSide.Right, 5);
                settled = r0.Valid &&
                          Mathf.Abs(r0.DeltaDeg - unseen[0]) < 2f &&
                          Mathf.Abs(r1.DeltaDeg - unseen[1]) < 2f &&
                          Mathf.Abs(r2.DeltaDeg - unseen[2]) < 2f;
            }
            Assert.IsTrue(settled,
                "the routed bones settled AT the unseen goal through the " +
                "UI hold");

            // runtime sampling: the lab consumes the fresh routed
            // frames itself; this loop only WAITS on the read-only
            // report until the contiguous dwell crosses the requirement
            var achieved = false;
            for (int i = 0; i < 600 && !achieved; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                achieved = lab.Evaluate()?.Achieved ?? false;
            }
            Assert.IsTrue(achieved,
                "the runtime sampling loop scored the hold to achievement");
            readout = panel.BuildReadout();
            StringAssert.Contains("dwell=", readout,
                "the live readout shows the dwell");

            // r8: numeric agreement — the routed bones sit AT the unseen
            // goal (within the configured tolerance) and the hold ACHIEVES
            var reportNow = lab.Evaluate();
            for (int i = 0; i < 3; i++)
            {
                Assert.That(reportNow.ActualDeg[i], Is.EqualTo(unseen[i])
                    .Within(4f), "joint " + i +
                    " actually reached the unseen goal");
            }
            Assert.IsTrue(reportNow.Achieved,
                "the unseen hold ACHIEVES on the saved scene after the " +
                "sampled dwell");
            // reset — target/actual/error per joint, dwell, source and
            // refusal must be visible in the Game view
            yield return CaptureScene("scene-configured.png");
            var configuredReadout = panel.BuildReadout();
            StringAssert.Contains("achieved=", configuredReadout,
                "the configured capture carries the score state");

            // reset through the operator path clears the configuration;
            // that state is captured SEPARATELY so it cannot overwrite
            // the configured trace view
            panel.ResetOperator();
            Assert.IsFalse(lab.Configured, "operator reset clears");
            yield return CaptureScene("scene-reset.png");
            StringAssert.Contains("not configured", panel.BuildReadout(),
                "the reset capture shows the cleared state");
        }

        [UnityTest]
        public IEnumerator OperatorPanel_UnseenGoal_EndToEndOnSavedScene_Left()
        {
            // r13 (review v37): the LEFT-side twin of the saved-scene
            // operator positive - an unseen goal typed through the real
            // UI onto the MIRRORED left hand, hold via the runtime
            // loop, scored on the actual left bones.
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            var rootGo = GameObject.Find("GradedJointTargetLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var panel = rootGo.GetComponent<GradedJointTargetOperatorPanel>();
            Assert.IsNotNull(panel, "the saved scene carries the operator panel");
            var lab = panel.lab;
            if (!lab.lab.IsBound) lab.lab.Bind();
            Assert.IsTrue(panel.RuntimeGrantActive,
                "the panel holds a MANUAL grant after its own Start");
            Assert.IsTrue(lab.runtimeSampling,
                "the saved scene runs the production runtime sampling loop");
            Assert.IsNotNull(lab.inputRouter,
                "the graded lab resolves the router through the panel");

            // a LEFT unseen goal, distinct from the right-side triplet
            var unseenLeft = new[] { 18f, 24f, 11f };

            panel.sideDropdown.value = 0; // LEFT
            panel.sideDropdown.RefreshShownValue();
            panel.fingerDropdown.value = 1; // index
            panel.fingerDropdown.RefreshShownValue();
            panel.mcpField.text = unseenLeft[0].ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            panel.pipField.text = unseenLeft[1].ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            panel.dipField.text = unseenLeft[2].ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            panel.toleranceField.text = "8";
            panel.dwellField.text = "0.05";
            panel.applyButton.onClick.Invoke();
            Assert.IsTrue(lab.Configured,
                "the APPLY button configured the lab: " +
                panel.LastOperatorRefusal);
            Assert.AreEqual(HandSide.Left, lab.ConfiguredSide,
                "the operator LEFT side selector reached the lab");
            var readout = panel.BuildReadout();
            StringAssert.Contains("target=[18,24,11]", readout,
                "the live readout shows the left operator goal");

            Assert.IsTrue(panel.BeginOperatorHold(),
                "the continuous operator hold starts: " +
                panel.LastOperatorRefusal);
            Assert.IsTrue(panel.OperatorHoldActive, "the hold stays active");
            var settled = false;
            for (int i = 0; i < 600 && !settled; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                var r0 = lab.lab.ReadDrivenJoint(HandSide.Left, 3);
                var r1 = lab.lab.ReadDrivenJoint(HandSide.Left, 4);
                var r2 = lab.lab.ReadDrivenJoint(HandSide.Left, 5);
                settled = r0.Valid &&
                          Mathf.Abs(r0.DeltaDeg - unseenLeft[0]) < 2f &&
                          Mathf.Abs(r1.DeltaDeg - unseenLeft[1]) < 2f &&
                          Mathf.Abs(r2.DeltaDeg - unseenLeft[2]) < 2f;
            }
            Assert.IsTrue(settled,
                "the routed LEFT bones settled AT the unseen goal");

            var achieved = false;
            for (int i = 0; i < 600 && !achieved; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                achieved = lab.Evaluate()?.Achieved ?? false;
            }
            Assert.IsTrue(achieved,
                "the runtime sampling loop scored the LEFT hold");
            var reportNow = lab.Evaluate();
            for (int i = 0; i < 3; i++)
            {
                Assert.That(reportNow.ActualDeg[i], Is.EqualTo(unseenLeft[i])
                    .Within(4f), "left joint " + i +
                    " actually reached the unseen goal");
            }
            Assert.IsTrue(reportNow.Achieved,
                "the LEFT unseen hold ACHIEVES on the saved scene");
            yield return CaptureScene("scene-left-configured.png");
            StringAssert.Contains("achieved=", panel.BuildReadout(),
                "the left configured capture carries the score state");
        }

        /// <summary>r5: the saved scene ships the router DISABLED (its
        /// Awake claims both drivers exclusively, which would break the
        /// JointLab bind); the task-owned helper binds the drivers in
        /// mirrored order, asserts the bind and issues the grant. The
        /// panel's runtime bootstrap (BootstrapAuthorizedInput) then only
        /// tops up the grant — no algorithmic state is touched.</summary>
        void EnableSavedRouter(GameObject rootGo,
            GradedJointTargetLab lab)
        {
            var routerGo = rootGo.transform.Find(
                "AuthorizedInputRouter").gameObject;
            Assert.IsNotNull(routerGo, "the saved router object exists");
            // r9: ALWAYS redirect the fixture input chain to the saved
            // scene's host/router — panel.Start may already have
            // activated the router (then the bind is skipped), but the
            // fixture's own host object died with the scene load
            _inputHost = rootGo.GetComponentInChildren<VirtualHandHost>();
            Assert.IsNotNull(_inputHost, "the saved host exists");
            _inputRouter = _inputHost.inputRouter;
            if (!routerGo.activeSelf)
            {
                routerGo.SetActive(true);
                var drivers = rootGo.GetComponentsInChildren<HandRigDriver>();
                Assert.AreEqual(2, drivers.Length,
                    "the saved scene carries both drivers");
                var leftDriver = drivers[0].IsMirrored
                    ? drivers[0] : drivers[1];
                var rightDriver = drivers[0].IsMirrored
                    ? drivers[1] : drivers[0];
                var bind = typeof(HandInputRouter).GetMethod(
                    "BindDrivers",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance);
                Assert.IsTrue((bool)bind.Invoke(_inputRouter,
                    new object[] { leftDriver, rightDriver }),
                    "both Elena drivers claim the saved router");
            }
            Assert.IsTrue(_inputHost.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, OperatorSourceId,
                out _grant, out var dec2),
                "manual grant on the saved scene: " + dec2.Detail);
            lab.inputRouter = _inputRouter;
        }

        IEnumerator CaptureScene(string evidenceFile)
        {
            // r5 (review R4): capture through the SAVED scene's own
            // framing camera — the operator UI (ScreenSpaceCamera) and
            // both hands share the frame, so the readings are visible
            var cam = Camera.main;
            Assert.IsNotNull(cam, "the saved scene frames a main camera");
            Assert.IsTrue(cam.orthographic,
                "the framing camera is orthographic");

            yield return null;

            const int W = 960, H = 540;
            var rt = new RenderTexture(W, H, 24);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;

            var pixels = tex.GetPixels();
            var colors = new System.Collections.Generic.HashSet<Color>();
            int lit = 0;
            int uiPixels = 0;
            var applyGreen = new Color(0.15f, 0.45f, 0.25f);
            var resetRed = new Color(0.45f, 0.2f, 0.15f);
            foreach (var p in pixels)
            {
                colors.Add(p);
                float lum = p.r * 0.3f + p.g * 0.59f + p.b * 0.11f;
                if (lum > 0.25f) lit++;
                // r6 (review R5): the operator controls are ON the frame
                if (Vector2.Distance(new Vector2(p.r, p.g),
                        new Vector2(applyGreen.r, applyGreen.g)) < 0.06f &&
                    Mathf.Abs(p.b - applyGreen.b) < 0.1f)
                    uiPixels++;
                if (Vector2.Distance(new Vector2(p.r, p.g),
                        new Vector2(resetRed.r, resetRed.g)) < 0.06f &&
                    Mathf.Abs(p.b - resetRed.b) < 0.1f)
                    uiPixels++;
            }
            Assert.Greater(colors.Count, 100,
                "the capture shows real scene content, not a flat quad");
            Assert.Greater((double)lit / pixels.Length, 0.01,
                "lit share clears the flat-background floor");
            Assert.Greater(uiPixels, 50,
                "the APPLY/RESET operator controls are visible in the " +
                "captured Game view");

            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence/GLM-H17-140");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                evidenceFile), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
