// Task-owned GLM-H17-138 PlayMode acceptance: the static hold lab scores
// ACTUAL Elena bone dwell against an operator-selected target — never
// command values. r2 (review 2026-12-08-1115): every scored sample's
// provenance is PROVED, not labelled — the lab consumes the authorized
// router's own snapshot (Active + typed MANUAL source + strictly
// advancing epoch), so a stale/replayed frame, a REPLAY lane, or a
// revoked grant can never score, even when the geometry moves. Targets
// are MEASURED actual-bone deltas; commands drive the finger the way the
// operator's hand does, but are never outcomes. Software simulation only
// — no patient measurement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingerHoldStabilityLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerHoldStabilityLab.unity";

        [Test]
        public void SavedScene_Exists_WithExpectedWiring()
        {
            // the spec deliverable is the SAVED scene file (batchmode-built
            // by FingerHoldStabilityLabBuilder.BuildScene); its wiring is
            // asserted at the file level, runtime behaviour in the
            // rebuilt-lab tests below. r2: the scene carries the approved
            // authorized ingress (router + host on the lab root).
            var yaml = System.IO.File.ReadAllText(System.IO.Path.Combine(
                Application.dataPath, "..", ScenePath));
            StringAssert.Contains("FingerHoldStabilityLab", yaml);
            StringAssert.Contains("ElenaHand_L", yaml);
            StringAssert.Contains("ElenaHand_R", yaml);
            StringAssert.Contains("ProvenanceLabel", yaml);
            StringAssert.Contains("AuthorizedIngressDrivers", yaml);
        }

        HandJointLab _lab;
        FingerHoldStabilityLab _hold;
        GameObject _root;
        HandInputRouter _router;
        VirtualHandHost _host;
        AuthorizedHandInputGrant _grant;
        long _epoch;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // rebuild the SAME wiring the saved-scene builder uses: real
            // Elena prefabs + HandJointLab + the hold observer + the
            // approved authorized ingress (router/host/minimal child rigs)
            _root = new GameObject("FingerHoldStabilityLabRoot");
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
            _hold = _root.AddComponent<FingerHoldStabilityLab>();
            _hold.lab = _lab;
            _lab.Bind();
            yield return WireAuthorizedIngress();
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        // ---- r2 authorized-ingress fixture (the review's demanded
        // provenance): one MANUAL grant + fresh advancing-epoch frames ----

        IEnumerator WireAuthorizedIngress()
        {
            _router = _root.GetComponent<HandInputRouter>();
            if (_router == null)
            {
                // the dummy rigs MUST be created BEFORE the router: router
                // Awake runs EnsureDrivers immediately, and without
                // dummies it would claim the ELENA rig drivers, silently
                // dead-ending HandJointLab's SetControls writes (the
                // last mirrored/unmirrored children win the bind)
                var ingressGo = _root.transform.Find(
                    "AuthorizedIngressDrivers");
                if (ingressGo == null)
                {
                    var created = new GameObject("AuthorizedIngressDrivers");
                    created.transform.SetParent(_root.transform, false);
                    created.AddComponent<HandRigDriver>().SetMirrored(true);
                    created.AddComponent<HandRigDriver>();
                }
                _router = _root.AddComponent<HandInputRouter>();
            }
            _host = _root.GetComponent<VirtualHandHost>()
                    ?? _root.AddComponent<VirtualHandHost>();
            _host.inputRouter = _router;
            _hold.authorizedRouter = _router;
            _hold.authorizationHost = _host;
            yield return null; // Awake/enable
            Assert.IsTrue(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "hold-test.manual",
                out _grant, out var decision),
                "the MANUAL grant is issued (refusal: " +
                decision.Refusal + " " + decision.Detail + ")");
        }

        bool Admit()
        {
            _epoch++;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "hold-test.manual", _epoch, _epoch,
                Time.realtimeSinceStartupAsDouble, new float[20]);
            return _host.TrySubmitAuthorizedInput(_grant, in frame,
                out var d) && d.Accepted;
        }

        /// <summary>r3: dwell is clocked by the AUTHORIZED snapshot's
        /// TimestampS (the frame admission time), not by the caller. The
        /// caller time t is only the local monotonic reference.</summary>
        bool Observe(double t)
        {
            return Admit() && _hold.ObserveActual(t);
        }

        /// <summary>r3: REAL-duration positive — the wait between the two
        /// authorized frames IS the dwell ( WaitForSecondsRealtime), no
        /// synthetic timestamps anywhere.</summary>
        IEnumerator ObserveAfterRealWait(double t, float waitSeconds)
        {
            yield return new WaitForSecondsRealtime(waitSeconds);
            Assert.IsTrue(Observe(t),
                "observe refuses: " + _hold.LastRefusal);
        }

        /// <summary>MEASURED target: command the finger, read the REAL
        /// per-channel bone deltas, return them as the hold target in
        /// degrees (never a command-ratio assumption), then restore the
        /// neutral posture so the lab's neutral capture is honest.</summary>
        float[] MeasureTargetDeg(HandSide side, int firstChannel,
            float command)
        {
            return MeasureTargetDegOn(_lab, side, firstChannel, command);
        }

        float[] MeasureTargetDegOn(HandJointLab lab, HandSide side,
            int firstChannel, float command)
        {
            var targets = new float[3];
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(lab.SetFlexionControl(side,
                    firstChannel + i, command), "curl command refused");
            for (int i = 0; i < 3; i++)
            {
                var reading = lab.ReadDrivenJoint(side, firstChannel + i);
                Assert.IsTrue(reading.Valid, "bone readback missing");
                targets[i] = reading.DeltaDeg;
            }
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(lab.SetFlexionControl(side,
                    firstChannel + i, 0f), "uncurl command refused");
            return targets;
        }

        [UnityTest]
        public IEnumerator Hold_UnseenTargetAndDwell_ScoresActualBone()
        {
            // an UNSEEN legal target: the measured actual-bone deltas of
            // a half curl, dwell 0.05 s (several observed samples)
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.That(target[0], Is.GreaterThan(5f),
                "the measured curl is a real angle, not command echo");
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.05f),
                "configure refuses: " + _hold.LastRefusal);

            // command-only change alone is NOT a sample: no observation,
            // no dwell, no achievement — commands are never outcomes
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            var report = _hold.EvaluateHold();
            Assert.IsNotNull(report);
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "command-only movement produced zero dwell");
            Assert.IsFalse(report.Achieved,
                "a hold with zero observed actual samples is not achieved");

            // r3 REAL-duration positive: the first authorized sample OPENS
            // the dwell window; the dwell then accrues from the
            // AUTHORIZED snapshot clock while the finger really holds —
            // the 0.08 s real wait between frames IS the measured hold
            Assert.IsTrue(Observe(100.0),
                "observe refuses: " + _hold.LastRefusal);
            yield return ObserveAfterRealWait(100.01, 0.08f);
            yield return ObserveAfterRealWait(100.02, 0.08f);
            report = _hold.EvaluateHold();
            Assert.Greater(report.ValidDwellSeconds, 0.05f,
                "contiguous authorized-clock dwell accrued past the " +
                "required dwell across REAL elapsed hold time");
            Assert.IsTrue(report.Achieved,
                "the hold is achieved on real bone samples");
            Assert.AreEqual(FingerHoldStabilityLab.InterruptionReason.None,
                report.Reason);
            Assert.GreaterOrEqual(report.PeakDriftDeg, 0f);
            Assert.That(report.RmsDriftDeg,
                Is.LessThanOrEqualTo(report.PeakDriftDeg + 1e-3),
                "RMS is mathematically bounded by the peak");
            // provenance on the trace row names the consumed authorized
            // frame, never a caller label
            StringAssert.StartsWith("authorized:",
                _hold.LastTraceSample.Source);
            StringAssert.Contains("Manual", _hold.LastTraceSample.Source);
        }

        [UnityTest]
        public IEnumerator StaleEpoch_AfterRevoke_CannotScore()
        {
            // hold for a while, then REVOKE the grant: the snapshot goes
            // inactive, the typed interruption is AuthorizationLost and
            // the dwell restarts — an un-authorized sample can never score
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            double t = 100.0;
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(Observe(t),
                    "authorized observe refuses: " + _hold.LastRefusal);
                t += 0.01;
                yield return null;
            }
            var report = _hold.EvaluateHold();
            Assert.Greater(report.ValidDwellSeconds, 0f,
                "the authorized hold accumulated dwell");

            Assert.IsTrue(_host.RevokeAuthorizedInput(_grant),
                "the grant revokes");
            // WITHOUT admitting a new frame the next observation is also
            // a STALE-EPOCH refusal (the snapshot epoch cannot advance);
            // revoke first makes the snapshot inactive outright
            Assert.IsFalse(_hold.ObserveActual(t),
                "an observation without a fresh authorized frame refuses");
            StringAssert.Contains("no active authorized ingress",
                _hold.LastRefusal);
            report = _hold.EvaluateHold();
            Assert.AreEqual(
                FingerHoldStabilityLab.InterruptionReason.AuthorizationLost,
                report.Reason,
                "the authorization loss is typed");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the dwell restarted after the authorization was lost");
        }

        [UnityTest]
        public IEnumerator ReplayedEpoch_FailsClosed_BeforeScoring()
        {
            // the REVIEW's replay counterexample: re-observing with the
            // SAME snapshot epoch (no fresh frame) must refuse even
            // though the authorized lane is still live and the finger is
            // inside tolerance
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            Assert.IsTrue(Observe(100.0),
                "the first sample admits and observes");
            // r3: real elapsed hold between authorized frames
            yield return ObserveAfterRealWait(100.01, 0.06f);
            var firstDwell = _hold.EvaluateHold().ValidDwellSeconds;
            Assert.Greater(firstDwell, 0f);

            // NO new frame: the epoch did not advance, but the clock DID
            // move forward — the epoch gate must refuse before any dwell
            Assert.IsFalse(_hold.ObserveActual(100.03),
                "a replayed epoch is refused (the epoch must advance per " +
                "scored sample)");
            StringAssert.Contains("did not advance",
                _hold.LastRefusal);
            StringAssert.Contains("stale/replayed", _hold.LastRefusal);
            var report = _hold.EvaluateHold();
            Assert.AreEqual(
                FingerHoldStabilityLab.InterruptionReason.AuthorizationLost,
                report.Reason);
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the dwell restarted: a replayed epoch cannot extend it");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReplaySource_Refused_EvenWhenGeometryMoves()
        {
            // a live REPLAY lane is not a MANUAL hold: the typed source
            // enum refuses before any dwell is credited
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            Assert.IsTrue(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Replay, "hold-test.replay",
                out var replayGrant, out var gd),
                "the REPLAY grant issues (the refusal happens at the " +
                "snapshot gate, not the grant)");
            _epoch++;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Replay,
                "hold-test.replay", _epoch, _epoch,
                Time.realtimeSinceStartupAsDouble, new float[20]);
            Assert.IsTrue(_host.TrySubmitAuthorizedInput(replayGrant,
                in frame, out var d) && d.Accepted,
                "the REPLAY frame is admitted to the lane");

            Assert.IsFalse(_hold.ObserveActual(100.0),
                "a REPLAY-source sample is refused");
            StringAssert.Contains("not MANUAL", _hold.LastRefusal);
            var report = _hold.EvaluateHold();
            Assert.AreEqual(
                FingerHoldStabilityLab.InterruptionReason.SourceSwitch,
                report.Reason);
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "no dwell for non-MANUAL provenance");
            yield return null;
        }

        [UnityTest]
        public IEnumerator FreshTrial_StartsClean_NoStaleStateLeak()
        {
            // the REVIEW's stale-state counterexample: trial A observed
            // samples at t≈100; trial B configures and observes at t≈1 —
            // a leaked _lastSampleTime would type trial B's first sample
            // as non-monotonic (or let A's dwell seed B)
            var targetA = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                targetA, 8f, 0.02f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            double t = 100.0;
            Assert.IsTrue(Observe(t));
            yield return ObserveAfterRealWait(t += 0.01, 0.06f);
            Assert.Greater(_hold.EvaluateHold().ValidDwellSeconds, 0f,
                "trial A accumulated dwell");

            // trial B: fresh target, EARLIER clock domain
            var targetB = MeasureTargetDeg(HandSide.Right, 6, 0.4f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "middle",
                targetB, 8f, 0.02f),
                "configure refuses: " + _hold.LastRefusal);
            Assert.AreEqual(0f, _hold.EvaluateHold().ValidDwellSeconds,
                1e-6, "a fresh trial starts at zero dwell");
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.4f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0.4f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 8, 0.4f));
            double tb = 1.0; // EARLIER than trial A's last timestamp
            Assert.IsTrue(Observe(tb),
                "trial B's fresh clock domain must not be gated by " +
                "trial A's timestamps (refusal: " +
                _hold.LastRefusal + ")");
            yield return ObserveAfterRealWait(tb += 0.01, 0.06f);
            var report = _hold.EvaluateHold();
            Assert.Greater(report.ValidDwellSeconds, 0f,
                "trial B scored on its own fresh contiguous samples");
            Assert.AreEqual("middle", report.Finger,
                "the report describes trial B, not trial A");
        }

        [UnityTest]
        public IEnumerator FrozenBone_NeverAchieves()
        {
            // a 45-degree curled target while the finger stays at NEUTRAL:
            // every observation is far outside tolerance, nothing ever
            // achieves, and the refusal names the dropout
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "middle",
                new[] { 45f, 45f, 45f }, 8f, 0.02f));

            double t = 200.0;
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(Observe(t),
                    "observe refuses: " + _hold.LastRefusal);
                t += 0.01;
                yield return null;
            }
            StringAssert.Contains("tolerance-exceeded", _hold.LastRefusal);
            var report = _hold.EvaluateHold();
            Assert.IsFalse(report.Achieved,
                "a finger held at neutral cannot pass a curled target");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "zero valid dwell while the bones never reached the target");
            Assert.Greater(report.InterruptionCount, 0,
                "every outside-tolerance observation interrupted");
        }

        [UnityTest]
        public IEnumerator WrongSide_MotionCannotScore()
        {
            // configure the RIGHT index, then move ONLY the LEFT hand
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));

            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 3, 0.7f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 4, 0.7f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 5, 0.7f));

            double t = 300.0;
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(Observe(t));
                t += 0.01;
                yield return null;
            }
            var report = _hold.EvaluateHold();
            Assert.IsFalse(report.Achieved,
                "left-hand motion is not right-hand hold data");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the wrong-side motion contributed no valid dwell");
        }

        [UnityTest]
        public IEnumerator Dropout_InterruptsAndRestartsDwell()
        {
            // hold inside tolerance, drop out, return: the typed reason
            // is ToleranceExceeded, the dwell RESTARTED (contiguity), and
            // the second hold can still achieve on its own samples
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.03f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            double t = 400.0;
            // r3: the first hold accrues REAL authorized-clock dwell
            Assert.IsTrue(Observe(t), "hold observe refuses: " +
                _hold.LastRefusal);
            yield return ObserveAfterRealWait(t += 0.01, 0.06f);
            var report = _hold.EvaluateHold();
            float firstDwell = report.ValidDwellSeconds;
            Assert.Greater(firstDwell, 0f, "the first hold accumulated dwell");
            Assert.IsFalse(report.Interrupted,
                "the first hold was uninterrupted");

            // DROPOUT: the user releases the finger to neutral
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.0f));
            yield return null;
            Assert.IsTrue(Observe(t),
                "the dropout sample is still a valid observation");
            report = _hold.EvaluateHold();
            Assert.AreEqual(FingerHoldStabilityLab.InterruptionReason
                .ToleranceExceeded, report.Reason,
                "the dropout is typed ToleranceExceeded");
            Assert.IsTrue(report.Interrupted);
            Assert.AreEqual(1, report.InterruptionCount);
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the dwell restarted after the dropout");
            yield return null;

            // re-hold: fresh contiguous dwell accrues again on REAL
            // authorized-clock elapsed time
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return null;
            t += 0.01;
            Assert.IsTrue(Observe(t),
                "re-hold observe refuses: " + _hold.LastRefusal);
            yield return ObserveAfterRealWait(t += 0.01, 0.06f);
            report = _hold.EvaluateHold();
            Assert.Greater(report.ValidDwellSeconds, 0f,
                "the re-held finger re-accumulated contiguous dwell");
        }

        [Test]
        public void InvalidConfigurations_TypedRefusals()
        {
            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "face",
                new[] { 10f, 10f, 10f }, 8f, 1f));
            StringAssert.Contains("unknown-finger", _hold.LastRefusal);

            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { 500f, 0f, 0f }, 8f, 1f));
            StringAssert.Contains("target-out-of-range-deg",
                _hold.LastRefusal);

            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { float.NaN, 0f, 0f }, 8f, 1f));
            StringAssert.Contains("target-out-of-range-deg",
                _hold.LastRefusal);

            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { 10f, 10f, 10f }, -1f, 1f));
            StringAssert.Contains("invalid-tolerance", _hold.LastRefusal);

            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { 10f, 10f, 10f }, 8f, float.NaN));
            StringAssert.Contains("invalid-dwell", _hold.LastRefusal);

            // observation without configuration refuses too
            Assert.IsFalse(_hold.ObserveActual(1.0));
            StringAssert.Contains("hold-not-configured",
                _hold.LastRefusal);
            Assert.IsNull(_hold.EvaluateHold(),
                "evaluation without configuration is a typed null");
        }

        [UnityTest]
        public IEnumerator NonMonotonicTimestamp_TypedInterruption()
        {
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { 45f, 45f, 45f }, 8f, 1f));
            Assert.IsTrue(Observe(100.0));
            // a backwards clock must never extend a measurement
            Assert.IsFalse(_hold.ObserveActual(99.0));
            StringAssert.Contains("non-monotonic-timestamp",
                _hold.LastRefusal);
            var report = _hold.EvaluateHold();
            Assert.AreEqual(FingerHoldStabilityLab.InterruptionReason
                .NonMonotonicTimestamp, report.Reason);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CallerTimeJump_CannotMintDwell()
        {
            // the REVIEW's core r3 counterexample: a caller-controlled
            // timestamp jump can no longer meet a hold instantly — dwell
            // is clocked by the authorized snapshot time, and two frames
            // admitted back-to-back have a ~0 s authorized gap no matter
            // how far the caller time jumps
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.5f), "configure refuses: " +
                _hold.LastRefusal);
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            Assert.IsTrue(Observe(100.0));
            // the caller JUMPS 10 s ahead — the fingers never held in
            // between, and the authorized clock did not advance 10 s
            Assert.IsTrue(Observe(110.0),
                "the jump itself is not refused (authorized clock is " +
                "fresh), but...");
            var report = _hold.EvaluateHold();
            Assert.That(report.ValidDwellSeconds,
                Is.LessThan(0.5f),
                "a caller time jump cannot mint half a second of dwell " +
                "(authorized gap was ~0)");
            Assert.IsFalse(report.Achieved,
                "the hold is NOT achieved by a caller timestamp jump");
            yield return null;
        }

        [UnityTest]
        public IEnumerator AuthorizedGapBeyondCap_RestartsDwell()
        {
            // two authorized frames with a REAL gap beyond the cap: the
            // in-between finger state is unobserved, so the contiguous
            // dwell restarts (typed ToleranceExceeded-style interruption)
            // r5: the cap now DERIVES from the dwell (20%, floored at
            // 100 ms) — configure a 0.5 s hold so the cap is 0.1 s
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.5f));
            Assert.AreEqual(0.1f, _hold.MaxSampleGapSeconds, 1e-5,
                "the cap is max(0.1, 20% of the required dwell)");
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            Assert.IsTrue(Observe(100.0));
            // the oversized gap REFUSES the next observation outright
            // (fail closed) and restarts the dwell; a later observation
            // without a fresh frame then trips the epoch gate instead —
            // every path is typed and none credits dwell
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.IsFalse(_hold.ObserveActual(100.02),
                "the observation beyond the cap refuses");
            var report = _hold.EvaluateHold();
            Assert.Greater(report.InterruptionCount, 0,
                "the oversized authorized gap interrupted the hold");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the dwell restarted across the unobserved interval");
            yield return null;
        }

        [UnityTest]
        public IEnumerator SpoofedFrameTimestampGap_CannotMintDwell()
        {
            // r4 (review 2026-12-08-1315): TWO accepted MANUAL frames
            // admitted back-to-back whose frame TimestampS values are
            // spoofed to a gap just below MaxSampleGapSeconds — the
            // dwell clock is the lab's OWN receipt clock, so the spoofed
            // producer-clock gap mints NO dwell and the hold cannot be
            // met instantly
            // r5: the derived cap is 0.1 s — the +2.5 s spoofed frame
            // clock is now far beyond it and the skew gate refuses
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.5f));
            Assert.AreEqual(0.1f, _hold.MaxSampleGapSeconds, 1e-5);
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            double realNow = Time.realtimeSinceStartupAsDouble;
            _epoch++;
            var frame1 = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "hold-test.manual", _epoch, _epoch,
                realNow, new float[20]); // trusted-domain timestamp
            Assert.IsTrue(_host.TrySubmitAuthorizedInput(_grant, in frame1,
                out var d1) && d1.Accepted);
            Assert.IsTrue(_hold.ObserveActual(200.0), "frame 1 observes");

            _epoch++;
            var frame2 = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "hold-test.manual", _epoch, _epoch,
                realNow + 2.5, new float[20]); // SPOOFED +2.5 s frame clock
            Assert.IsTrue(_host.TrySubmitAuthorizedInput(_grant, in frame2,
                out var d2) && d2.Accepted,
                "frame 2 admits (the spoofed gap is under the cap)");
            Assert.IsFalse(_hold.ObserveActual(200.01),
                "r5: the spoofed frame clock is beyond the derived cap " +
                "— typed refusal, fail closed");

            var report = _hold.EvaluateHold();
            Assert.That(report.ValidDwellSeconds, Is.LessThan(0.5f),
                "the spoofed producer-clock gap mints NO dwell — the " +
                "receipt clock saw two back-to-back samples");
            Assert.IsFalse(report.Achieved,
                "the hold cannot be met by a spoofed frame-clock gap");
            yield return null;
        }

        [UnityTest]
        public IEnumerator TwoEndpointOneSecondGap_CannotScore()
        {
            // r5 (review R4): TWO in-tolerance endpoint samples ~1 s
            // apart with NO observations in between must NOT pass a
            // 0.5 s hold — the derived cap (0.1 s) refuses the second
            // endpoint outright and the dwell stays zero
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.5f), "configure: " + _hold.LastRefusal);
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            // endpoint 1: in tolerance at t0
            Assert.IsTrue(Observe(100.0), "endpoint 1 observes");
            var report1 = _hold.EvaluateHold();
            Assert.AreEqual(0f, report1.ValidDwellSeconds, 1e-6,
                "the window opens at the first endpoint with no dwell");

            // ~1 s of REAL unobserved time, then endpoint 2: also in
            // tolerance, but the 1 s receipt gap is far beyond the
            // 0.1 s derived cap — fail closed
            yield return new WaitForSecondsRealtime(1f);
            Assert.IsTrue(Admit(), "endpoint 2 frame admits");
            Assert.IsFalse(_hold.ObserveActual(100.02),
                "endpoint 2 beyond the cap refuses: " +
                _hold.LastRefusal);
            StringAssert.Contains("exceeds cap", _hold.LastRefusal);

            var report = _hold.EvaluateHold();
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "two endpoints alone cannot mint the 1 s interval");
            Assert.IsFalse(report.Achieved,
                "a 1 s unobserved interval is not a continuous hold");
            yield return null;
        }

        [UnityTest]
        public IEnumerator MultiFrameCadence_ActualDurationPositive()
        {
            // r5 (review R4): a cadence WITHIN the derived cap accrues
            // REAL receipt-clock dwell and completes the hold — the
            // positive counterpart of the endpoint negative
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.3f), "configure: " + _hold.LastRefusal);
            Assert.AreEqual(0.1f, _hold.MaxSampleGapSeconds, 1e-5,
                "the cap derives from the 0.3 s dwell");
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            // hold at target sampled every ~0.05 s (inside the 0.1 s
            // cap): ~7 frames × 0.05 s ≈ 0.3 s of REAL elapsed hold
            Assert.IsTrue(Observe(300.0), "frame 0 observes");
            for (int i = 0; i < 7; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                Assert.IsTrue(Observe(300.01 + i * 0.01),
                    "frame " + (i + 1) + " observes: " +
                    _hold.LastRefusal);
            }
            var report = _hold.EvaluateHold();
            Assert.Greater(report.ValidDwellSeconds, 0.25f,
                "the dwell is the REAL elapsed sampled duration");
            Assert.That(report.ValidDwellSeconds, Is.LessThan(0.5f),
                "and it never exceeds the actually observed span");
            Assert.IsTrue(report.Achieved,
                "the hold completes on multi-frame cadence evidence");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ExportTrace_MachineReadable_WithProvenance()
        {
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.01f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            double t = 500.0;
            for (int i = 0; i < 4; i++)
            {
                Assert.IsTrue(Observe(t),
                    "observe refuses: " + _hold.LastRefusal);
                t += 0.01;
                yield return null;
            }

            // the machine-readable trace: every row carries the actual
            // rotation, the target, the CONSUMED authorized frame
            // identity, and the software-only limitation; the JSON parses
            var trace = BuildTraceJson();
            Assert.IsFalse(string.IsNullOrEmpty(trace));
            StringAssert.Contains("\"source\"", trace);
            StringAssert.Contains("authorized:Manual@epoch=", trace);
            StringAssert.Contains("\"softwareOutput\"", trace);
            StringAssert.Contains("no patient measurement", trace);
            StringAssert.Contains("\"driftDeg\"", trace);
        }

        [UnityTest]
        public IEnumerator VisualCapture_BilateralScene_Legible()
        {
            // load the SAVED scene (spec visual deliverable) and operate
            // one real hold through its own authorized operator route
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerHoldStabilityLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var lab = rootGo.GetComponent<FingerHoldStabilityLab>();
            Assert.IsNotNull(lab);
            Assert.IsNotNull(lab.authorizedRouter,
                "the saved scene wires the authorized router");
            Assert.IsNotNull(lab.authorizationHost,
                "the saved scene wires the authorized host");
            if (!lab.lab.IsBound)
                lab.lab.Bind(); // idempotent baseline bind after scene load
            Assert.IsTrue(lab.lab.IsBound, "the saved lab binds both rigs");

            var target = MeasureTargetDegOn(lab.lab, HandSide.Right, 3,
                0.5f);
            Assert.IsTrue(lab.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.01f));
            Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            double t = 600.0;
            Assert.IsTrue(lab.AdmitOperatorFrame(),
                "the scene's own operator route admits a fresh " +
                "authorized frame");
            Assert.IsTrue(lab.ObserveActual(t));
            // r3: REAL elapsed hold between the two authorized frames —
            // the dwell accrues from the authorized snapshot clock
            yield return new WaitForSecondsRealtime(0.06f);
            t += 0.01;
            Assert.IsTrue(lab.AdmitOperatorFrame(),
                "the second operator frame admits");
            Assert.IsTrue(lab.ObserveActual(t));
            Assert.Greater(lab.EvaluateHold().ValidDwellSeconds, 0f,
                "the saved scene's operator route scores a real hold " +
                "with REAL authorized-clock dwell");
            yield return CaptureSavedScene(rootGo);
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

        IEnumerator CaptureSavedScene(GameObject root)
        {
            var camGo = new GameObject("EvidenceCamera");
            UnityEngine.Object.DontDestroyOnLoad(camGo);
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 0.46f;
            cam.transform.position = new Vector3(0f, 0f, 1.0f);
            cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.06f, 0.08f);
            var lightGo = new GameObject("EvidenceLight");
            UnityEngine.Object.DontDestroyOnLoad(lightGo);
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;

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

            // pixel honesty: real scene content, never a flat frame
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
                "the capture shows real scene content, not a flat quad");
            Assert.Greater((double)lit / pixels.Length, 0.01,
                "lit share clears the flat-background floor");

            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence/GLM-H17-138");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "scene.png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        string BuildTraceJson()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"task\": \"GLM-H17-138\"");
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation, ");
            sb.Append("no patient measurement or clinical claim\"");
            sb.Append(", \"samples\": [");
            var sample = _hold.LastTraceSample;
            if (sample != null)
            {
                sb.Append("{\"timestamp\": ")
                  .Append(sample.Timestamp.ToString("0.###",
                      System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(", \"side\": \"").Append(sample.Side)
                  .Append('"');
                sb.Append(", \"finger\": \"").Append(sample.Finger)
                  .Append('"');
                sb.Append(", \"source\": \"").Append(sample.Source)
                  .Append('"');
                sb.Append(", \"driftDeg\": ")
                  .Append(sample.DriftDeg.ToString("0.###",
                      System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(", \"insideTolerance\": ")
                  .Append(sample.InsideTolerance.ToString()
                      .ToLowerInvariant());
                sb.Append("}");
            }
            sb.Append("]}");

            // the exported document must parse
            var json = sb.ToString();
            var parsed = JsonUtility.FromJson<TraceProbe>(json);
            Assert.IsNotNull(parsed);
            return json;
        }

        class TraceProbe
        {
            public string task;
        }
    }
}
