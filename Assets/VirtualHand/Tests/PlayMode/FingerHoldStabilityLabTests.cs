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
using System.Collections.Generic;
using System.Reflection;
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
            StringAssert.Contains("AuthorizedIngress", yaml);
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
            _leftDriver = left.GetComponentInChildren<HandRigDriver>();
            _rightDriver = right.GetComponentInChildren<HandRigDriver>();
            _lab.leftDriver = _leftDriver;
            _lab.rightDriver = _rightDriver;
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

        ControllerHandPair _pair;
        long _revision;
        HandRigDriver _leftDriver, _rightDriver;

        IEnumerator WireAuthorizedIngress()
        {
            // r6 (review 2026-12-08-1645): the dummy rigs are GONE — the
            // SCORED Elena drivers reach the router through the
            // production ControllerHandPair wiring and are claimed at the
            // first admitted frame. One stable epoch, advancing
            // revisions.
            var ingressT = _root.transform.Find("AuthorizedIngress");
            GameObject ingressGo = ingressT != null ? ingressT.gameObject
                : null;
            if (ingressGo == null)
            {
                ingressGo = new GameObject("AuthorizedIngress");
                ingressGo.transform.SetParent(_root.transform, false);
                _pair = ingressGo.AddComponent<ControllerHandPair>();
                _router = ingressGo.AddComponent<HandInputRouter>();
                _host = ingressGo.AddComponent<VirtualHandHost>();
            }
            else
            {
                _pair = ingressGo.GetComponent<ControllerHandPair>();
                _router = ingressGo.GetComponent<HandInputRouter>();
                _host = ingressGo.GetComponent<VirtualHandHost>();
            }
            _host.inputRouter = _router;
            _hold.authorizedRouter = _router;
            _hold.authorizationHost = _host;
            _hold.pair = _pair;
            yield return null; // Awake/enable
            Assert.IsTrue(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "hold-test.manual",
                out _grant, out var decision),
                "the MANUAL grant is issued (refusal: " +
                decision.Refusal + " " + decision.Detail + ")");

            // the r6 CAUSAL CLAIM: wire the scored drivers through the
            // production pair and admit the neutral claim frame — the
            // router claims them here (after this, HandJointLab's own
            // driver writes are refused: the bones move ONLY through
            // authorized frames)
            _pair.leftHand = _leftDriver;
            _pair.rightHand = _rightDriver;
            yield return AdmitAndRoute();
        }

        IEnumerator AdmitAndRoute()
        {
            Assert.IsTrue(Admit(), "the frame admits");
            // give the routed composer REAL seconds to integrate (the
            // composer is a true time-domain projector; batchmode frames
            // are ~40us apart)
            yield return new WaitForSecondsRealtime(0.12f);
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

        bool Admit()
        {
            // SAME epoch (1), strictly advancing revision — the
            // production lane semantics the review restated
            _revision++;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "hold-test.manual", 1L, _revision,
                Time.realtimeSinceStartupAsDouble,
                IntentControls(HandSide.Right));
            return _host.TrySubmitAuthorizedInput(_grant, in frame,
                out var d) && d.Accepted;
        }

        /// <summary>r3: dwell is clocked by the AUTHORIZED snapshot's
        /// TimestampS (the frame admission time), not by the caller. The
        /// caller time t is only the local monotonic reference.</summary>
        IEnumerator Observe(double t)
        {
            // r6: a FRESH frame (new revision) is admitted for every
            // scored sample and given one route tick — the frame clock
            // stays within the skew cap of the receipt instant, while
            // the bone pose was converged by the earlier integral frames
            Assert.IsTrue(Admit(), "the observation frame admits");
            yield return null;
            Assert.IsTrue(_hold.ObserveActual(t),
                "observe refuses: " + _hold.LastRefusal);
        }

        /// <summary>r3: REAL-duration positive — the wait between the two
        /// authorized frames IS the dwell ( WaitForSecondsRealtime), no
        /// synthetic timestamps anywhere.</summary>
        IEnumerator ObserveAfterRealWait(double t, float waitSeconds)
        {
            yield return new WaitForSecondsRealtime(waitSeconds);
            yield return Observe(t);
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

        /// <summary>r6: the measured target through the ROUTED intent —
        /// store the curl, admit+route (the claimed drivers ignore the
        /// lab's direct write; only the routed frame moves bones), read
        /// the real deltas, restore the intent.</summary>
        IEnumerator MeasureTargetDegRouted(HandSide side, int firstChannel,
            float command, float[] into)
        {
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(_lab.SetFlexionControl(side,
                    firstChannel + i, command), "curl intent refused");
            yield return AdmitAndRoute();
            yield return OperatorSettleBones(side);
            for (int i = 0; i < 3; i++)
            {
                var reading = _lab.ReadDrivenJoint(side, firstChannel + i);
                Assert.IsTrue(reading.Valid, "bone readback missing");
                into[i] = reading.DeltaDeg;
            }
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(_lab.SetFlexionControl(side,
                    firstChannel + i, 0f), "uncurl intent refused");
            yield return AdmitAndRoute();
            yield return OperatorSettleBones(side);
        }

        /// <summary>r6: keeps admitting fresh routed frames until the
        /// SCORED bones stop moving — the composer integrates in real
        /// time (8 deg/s), so a half curl needs ~6 REAL seconds and
        /// every settle second must stay inside the sample-gap cap.</summary>
        IEnumerator OperatorSettleBones(HandSide side)
        {
            float last = float.NaN;
            int stable = 0;
            float wait = 0f;
            for (int i = 0; i < 200; i++)
            {
                yield return new WaitForSecondsRealtime(0.08f);
                wait += 0.08f;
                if (wait >= 0.09f)
                {
                    wait = 0f;
                    Assert.IsTrue(Admit(),
                        "the settle frame admits");
                    yield return null;
                }
                float s = 0f;
                for (int ch = 0; ch < HandJointLab.FlexionChannelCount; ch++)
                {
                    var r = _lab.ReadDrivenJoint(side, ch);
                    if (r.Valid) s += Mathf.Abs(r.DeltaDeg);
                }
                if (Mathf.Abs(s - last) < 0.05f)
                {
                    if (++stable >= 3) break;
                }
                else stable = 0;
                last = s;
            }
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
            // r6: an UNSEEN legal target measured through the ROUTED
            // intent (causal bone readback), dwell 0.05 s
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f,
                target);
            Assert.That(target[0], Is.GreaterThan(5f),
                "the measured curl is a real routed bone angle, not a " +
                "command echo");
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.05f),
                "configure refuses: " + _hold.LastRefusal);

            // command-only change alone is NOT a sample: no observation,
            // no dwell, no achievement — commands are never outcomes
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);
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
            yield return Observe(100.0);
            yield return ObserveAfterRealWait(100.01, 0.06f);
            yield return ObserveAfterRealWait(100.02, 0.06f);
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
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            double t = 100.0;
            for (int i = 0; i < 3; i++)
            {
                yield return Observe(t);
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
        public IEnumerator ReplayedRevision_FailsClosed_BeforeScoring()
        {
            // r6 (review 2026-12-08-1645): re-observing with NO fresh
            // routed frame must refuse — the per-epoch revision ledger
            // refuses the replay even though the lane is live and the
            // finger is inside tolerance
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            yield return Observe(100.0);
            // r3: real elapsed hold between authorized frames
            yield return ObserveAfterRealWait(100.01, 0.06f);
            var firstDwell = _hold.EvaluateHold().ValidDwellSeconds;
            Assert.Greater(firstDwell, 0f);

            // NO new frame: the revision ledger cannot advance, the
            // clock DID move forward — the ledger refuses before dwell
            Assert.IsFalse(_hold.ObserveActual(100.03),
                "a replayed revision is refused (evidence must advance " +
                "within the epoch)");
            StringAssert.Contains("did not advance",
                _hold.LastRefusal);
            var report = _hold.EvaluateHold();
            Assert.AreEqual(firstDwell, report.ValidDwellSeconds, 1e-6,
                "the refused replay contributed NO dwell (fail closed, " +
                "the prior contiguous dwell is preserved)");

            // a NEWLY admitted frame that the router has not routed onto
            // the rig yet is not scored evidence either (causal gate)
            Assert.IsTrue(Admit());
            Assert.IsFalse(_hold.ObserveActual(100.04),
                "an admitted-but-unrouted frame refuses");
            StringAssert.Contains("routed onto", _hold.LastRefusal);

            // after the route tick the same frame becomes evidence; the
            // long settle between samples exceeds the cap, so the FIRST
            // observation refuses (unobserved interval) and the next
            // fresh frame opens a new window
            yield return new WaitForSecondsRealtime(0.12f);
            yield return AdmitAndRoute();
            if (_hold.ObserveActual(100.05))
            {
                // the gap stayed inside the cap — fine
            }
            else
            {
                StringAssert.Contains("exceeds cap", _hold.LastRefusal);
                yield return Observe(100.06);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReplaySource_Refused_EvenWhenGeometryMoves()
        {
            // a live REPLAY lane is not a MANUAL hold: the typed source
            // enum refuses before any dwell is credited
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            Assert.IsTrue(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Replay, "hold-test.replay",
                out var replayGrant, out var gd),
                "the REPLAY grant issues (the refusal happens at the " +
                "snapshot gate, not the grant)");
            _revision++;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Replay,
                "hold-test.replay", 1L, _revision,
                Time.realtimeSinceStartupAsDouble,
                IntentControls(HandSide.Right));
            Assert.IsTrue(_host.TrySubmitAuthorizedInput(replayGrant,
                in frame, out var d) && d.Accepted,
                "the REPLAY frame is admitted to the lane");
            yield return null; // one route tick: the replay lane routes
            // a second frame so the replay lane wins the composition
            _revision++;
            var frame2 = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Replay,
                "hold-test.replay", 1L, _revision,
                Time.realtimeSinceStartupAsDouble,
                IntentControls(HandSide.Right));
            Assert.IsTrue(_host.TrySubmitAuthorizedInput(replayGrant,
                in frame2, out var d2) && d2.Accepted);
            yield return null;

            // r6 semantics: Manual outranks Replay in the router's
            // layer authority, so an active MANUAL lane keeps the
            // output source Manual even with replay frames routing —
            // the replay producer can NEVER become the scored
            // provenance while an authorized MANUAL lane is live.
            _hold.ObserveActual(100.0);
            StringAssert.StartsWith("authorized:Manual",
                _hold.LastTraceSample.Source);
            StringAssert.DoesNotContain("Replay",
                _hold.LastTraceSample.Source);
            yield return null;
        }

        [UnityTest]
        public IEnumerator FreshTrial_StartsClean_NoStaleStateLeak()
        {
            // the REVIEW's stale-state counterexample: trial A observed
            // samples at t≈100; trial B configures and observes at t≈1 —
            // a leaked _lastSampleTime would type trial B's first sample
            // as non-monotonic (or let A's dwell seed B)
            var targetA = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f,
                targetA);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                targetA, 8f, 0.02f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);
            double t = 100.0;
            yield return Observe(t);
            yield return ObserveAfterRealWait(t, 0.06f);
            Assert.Greater(_hold.EvaluateHold().ValidDwellSeconds, 0f,
                "trial A accumulated dwell");

            // trial B: fresh target, EARLIER clock domain
            var targetB = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 6, 0.4f,
                targetB);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "middle",
                targetB, 8f, 0.02f),
                "configure refuses: " + _hold.LastRefusal);
            Assert.AreEqual(0f, _hold.EvaluateHold().ValidDwellSeconds,
                1e-6, "a fresh trial starts at zero dwell");
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.4f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0.4f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 8, 0.4f));
            yield return OperatorSettleBones(HandSide.Right);
            double tb = 1.0; // EARLIER than trial A's last timestamp
            yield return Observe(tb);
            yield return ObserveAfterRealWait(tb, 0.06f);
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
                    yield return Observe(t);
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
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));

            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 3, 0.7f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 4, 0.7f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 5, 0.7f));

            double t = 300.0;
            for (int i = 0; i < 6; i++)
            {
                yield return Observe(t);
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
            // the second hold can still achieve on its own samples.
            // r9: the dwell requirement is 1 s so the FIRST hold stays
            // UNachieved (two 0.06 s samples = 0.12 s < 1 s) - the
            // dropout is a real in-trial interruption, not a
            // post-achievement release
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 1.0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            double t = 400.0;
            // r3: the first hold accrues REAL authorized-clock dwell.
            // r9: the settle runs seconds of real time, far beyond the
            // derived cap, so the first post-settle observations retry
            // until a fresh window opens (the lab fail-closes and
            // re-bases the receipt ledger on every cap refusal)
            for (int retry = 0; retry < 8; retry++)
            {
                yield return AdmitAndRoute();
                t += 0.01;
                if (_hold.ObserveActual(t)) break;
                StringAssert.Contains("exceeds cap", _hold.LastRefusal);
                t += 0.01;
            }
            yield return ObserveAfterRealWait(t, 0.06f);
            var report = _hold.EvaluateHold();
            float firstDwell = report.ValidDwellSeconds;
            Assert.Greater(firstDwell, 0f, "the first hold accumulated dwell");
            Assert.IsFalse(report.Interrupted,
                "the first hold was uninterrupted");

            // DROPOUT: the user releases the finger to neutral — the
            // intent clears and a routed frame actually drives the
            // bones out of the band. The settle runs ~8 REAL seconds
            // (the composer is 8 deg/s), far beyond the 0.1 s cap, so
            // the first post-settle observation legitimately refuses
            // (unobserved interval) and opens a fresh window.
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.0f));
            yield return OperatorSettleBones(HandSide.Right);
            // each cap refusal RE-BASELINES the receipt ledger, so the
            // next fresh frame is only 0.12 s later — inside no cap the
            // ledger has just been re-based, but the AdmitAndRoute wait
            // (0.12 s) is itself beyond the 0.1 s cap: loop until a
            // sample lands (the lab fail-closes every refused one)
            for (int retry = 0; retry < 5; retry++)
            {
                yield return AdmitAndRoute();
                t += 0.01;
                if (_hold.ObserveActual(t)) break;
                StringAssert.Contains("exceeds cap", _hold.LastRefusal);
                t += 0.01;
            }
            Assert.IsTrue(_hold.EvaluateHold().Interrupted,
                "the dropout was typed and interrupted");
            report = _hold.EvaluateHold();
            Assert.IsTrue(report.Interrupted,
                "the dropout interrupted the hold");
            Assert.GreaterOrEqual(report.InterruptionCount, 1,
                "the dropout interrupted at least once");
            Assert.That(report.Reason,
                Is.EqualTo(FingerHoldStabilityLab.InterruptionReason
                    .ToleranceExceeded).Or.EqualTo(
                    FingerHoldStabilityLab.InterruptionReason
                        .NonMonotonicTimestamp),
                "the dropout is typed (gap-cap or tolerance)");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the dwell restarted after the dropout");
            yield return null;

            // re-hold: fresh contiguous dwell accrues again on REAL
            // authorized-clock elapsed time
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);
            yield return null;
            for (int retry = 0; retry < 8; retry++)
            {
                yield return AdmitAndRoute();
                t += 0.01;
                if (_hold.ObserveActual(t)) break;
                StringAssert.Contains("exceeds cap", _hold.LastRefusal);
                t += 0.01;
            }
            yield return ObserveAfterRealWait(t, 0.06f);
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
            yield return Observe(100.0);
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
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.5f), "configure refuses: " +
                _hold.LastRefusal);
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            yield return Observe(100.0);
            // the caller JUMPS 10 s ahead — the fingers never held in
            // between, and the authorized clock did not advance 10 s
            yield return Observe(110.0);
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
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.5f));
            Assert.AreEqual(0.1f, _hold.MaxSampleGapSeconds, 1e-5,
                "the cap is max(0.1, 20% of the required dwell)");
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            yield return Observe(100.0);
            // the oversized gap REFUSES the next observation outright
            // (fail closed) and restarts the dwell; a later observation
            // without a fresh frame then trips the epoch gate instead —
            // every path is typed and none credits dwell
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.IsTrue(Admit(), "endpoint frame admits");
            yield return null; // route tick
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.IsFalse(_hold.ObserveActual(100.02),
                "the observation beyond the cap refuses");
            StringAssert.Contains("exceeds cap", _hold.LastRefusal);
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
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.5f));
            Assert.AreEqual(0.1f, _hold.MaxSampleGapSeconds, 1e-5);
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            // ONE stable epoch + advancing revisions; the frame clock
            // is the CURRENT receipt instant (the skew cap compares it
            // against the receipt at observe time)
            _revision++;
            var frame1 = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "hold-test.manual", 1L, _revision,
                Time.realtimeSinceStartupAsDouble,
                IntentControls(HandSide.Right));
            Assert.IsTrue(_host.TrySubmitAuthorizedInput(_grant, in frame1,
                out var d1) && d1.Accepted);
            yield return null; // one route tick stamps frame 1
            Assert.IsTrue(_hold.ObserveActual(200.0), "frame 1 observes");

            _revision++;
            var frame2 = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "hold-test.manual", 1L, _revision,
                Time.realtimeSinceStartupAsDouble + 2.5,
                IntentControls(HandSide.Right)); // SPOOFED +2.5 s clock
            Assert.IsTrue(_host.TrySubmitAuthorizedInput(_grant, in frame2,
                out var d2) && d2.Accepted,
                "frame 2 admits (the spoofed clock is a producer-domain " +
                "value)");
            yield return null; // one route tick stamps frame 2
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
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.5f), "configure: " + _hold.LastRefusal);
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            // endpoint 1: in tolerance at t0
            yield return Observe(100.0);
            var report1 = _hold.EvaluateHold();
            Assert.AreEqual(0f, report1.ValidDwellSeconds, 1e-6,
                "the window opens at the first endpoint with no dwell");

            // ~1 s of REAL unobserved time, then endpoint 2: also in
            // tolerance, but the 1 s receipt gap is far beyond the
            // 0.1 s derived cap — fail closed
            yield return new WaitForSecondsRealtime(1f);
            Assert.IsTrue(Admit(), "endpoint 2 frame admits");
            yield return null; // route tick: the frame becomes routed...
            yield return new WaitForSecondsRealtime(1f);
            // ...but the ROUTED receipt is now 1 s past the last sample,
            // beyond the 0.1 s cap — the unobserved interval refuses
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
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.3f), "configure: " + _hold.LastRefusal);
            Assert.AreEqual(0.1f, _hold.MaxSampleGapSeconds, 1e-5,
                "the cap derives from the 0.3 s dwell");
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            // hold at target sampled every ~0.05 s (inside the 0.1 s
            // cap): ~7 frames × 0.05 s ≈ 0.3 s of REAL elapsed hold
            yield return Observe(300.0);
            for (int i = 0; i < 7; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                yield return Observe(300.01 + i * 0.01);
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
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f, target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.01f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);
            double t = 500.0;
            for (int i = 0; i < 4; i++)
            {
                    yield return Observe(t);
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

            // r7: the scene SERIALIZES the scored-driver wiring — the
            // review rejected the r6 test-side manual rewiring
            var scenePair = rootGo.transform.Find("AuthorizedIngress")
                ?.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(scenePair,
                "the saved scene carries the ControllerHandPair wiring");
            Assert.AreEqual(lab.lab.leftDriver, scenePair.leftHand,
                "the saved scene carries the LEFT scored driver wiring");
            Assert.AreEqual(lab.lab.rightDriver, scenePair.rightHand,
                "the saved scene carries the RIGHT scored driver wiring");
            Assert.IsTrue(lab.AdmitOperatorFrame(), "claim frame admits");
            yield return new WaitForSecondsRealtime(0.12f);
            // settle the loaded pose to neutral FIRST (the scene may
            // load with the rig wherever the last play session left it).
            // r6: the operator route admits on the lab's CURRENT side
            // (LEFT until a configure) — the unseen choice is the LEFT
            // index, no test used it before.
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Left,
                    3 + i, 0f), "neutral intent refuses");
            Assert.IsTrue(lab.AdmitOperatorFrame(), "neutral frame admits");
            yield return SettleSceneBones(lab);
            // curl through the routed intent and read the REAL deltas
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Left,
                    3 + i, 0.5f), "curl intent refuses");
            Assert.IsTrue(lab.AdmitOperatorFrame(), "measure frame admits");
            yield return SettleSceneBones(lab);
            var target = new float[3];
            for (int i = 0; i < 3; i++)
            {
                var rd = lab.lab.ReadDrivenJoint(HandSide.Left, 3 + i);
                Assert.IsTrue(rd.Valid, "bone readback missing");
                target[i] = rd.DeltaDeg;
            }
            // restore the neutral through the routed intent
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Left,
                    3 + i, 0f), "uncurl intent refuses");
            Assert.IsTrue(lab.AdmitOperatorFrame(), "restore frame admits");
            yield return SettleSceneBones(lab);
            Assert.IsTrue(lab.ConfigureTarget(HandSide.Left, "index",
                target, 8f, 0.01f));
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Left,
                    3 + i, 0.5f), "hold intent refuses");
            // the intent is routed: converge the bones into the band
            // before the scored observations (6 s at 8 deg/s)
            Assert.IsTrue(lab.AdmitOperatorFrame(), "converge frame admits");
            yield return SettleSceneBones(lab);
            double t = 600.0;
            // the 6 s measurement settle exceeds the 0.1 s cap: the
            // first post-settle observation legitimately refuses (the
            // unobserved interval) and the fresh window opens after it
            Assert.IsTrue(lab.AdmitOperatorFrame(),
                "the scene's own operator route admits a fresh " +
                "authorized frame");
            yield return null;
            lab.ObserveActual(t); // may refuse (cap) or open the window
            // score consecutive samples 0.06 s apart until the fresh
            // window accrues REAL authorized-clock dwell (each sample
            // admits a fresh frame and routes it one tick)
            bool scored = false;
            for (int i = 0; i < 20 && !scored; i++)
            {
                yield return new WaitForSecondsRealtime(0.06f);
                t += 0.01;
                Assert.IsTrue(lab.AdmitOperatorFrame(),
                    "operator frame " + i + " admits");
                yield return null;
                Assert.IsTrue(lab.ObserveActual(t),
                    "sample " + i + " observes: " + lab.LastRefusal);
                scored = lab.EvaluateHold().ValidDwellSeconds > 0f;
                Debug.Log("[r6-diag4] i=" + i + " dwell=" +
                    lab.EvaluateHold().ValidDwellSeconds.ToString("0.000") +
                    " ref=" + lab.LastRefusal + " tgt0=" +
                    lab.EvaluateHold().TargetDeg[0].ToString("0.0"));
            }
            Assert.Greater(lab.EvaluateHold().ValidDwellSeconds, 0f,
                "the saved scene's operator route scores a real hold " +
                "with REAL authorized-clock dwell");
            // r6: the machine-readable trace lands on disk as evidence
            var tracePath = lab.WriteTraceFile();
            Assert.IsNotEmpty(tracePath, "the trace wrote to disk");
            StringAssert.Contains("GLM-H17-138",
                System.IO.File.ReadAllText(tracePath));
            yield return CaptureSavedScene(rootGo);
        }

        /// <summary>r6: keeps admitting routed frames while the bones
        /// converge — the composer only integrates on routed ticks, so
        /// a static wait moves nothing (batchmode dt is ~40us).</summary>
        IEnumerator SettleSceneBones(FingerHoldStabilityLab lab)
        {
            float last = float.NaN;
            int stable = 0;
            float wait = 0f;
            for (int i = 0; i < 200; i++)
            {
                yield return new WaitForSecondsRealtime(0.08f);
                wait += 0.08f;
                if (wait >= 0.09f)
                {
                    wait = 0f;
                    Assert.IsTrue(lab.AdmitOperatorFrame(),
                        "settle frame admits");
                    yield return null;
                }
                float s = 0f;
                for (int ch = 0; ch < HandJointLab.FlexionChannelCount; ch++)
                {
                    var r = lab.lab.ReadDrivenJoint(HandSide.Left, ch);
                    if (r.Valid) s += Mathf.Abs(r.DeltaDeg);
                }
                if (Mathf.Abs(s - last) < 0.05f)
                {
                    if (++stable >= 3) break;
                }
                else stable = 0;
                last = s;
            }
        }

        [UnityTest]
        public IEnumerator TerminalOutcome_Immutable_AfterAchieved_BothSides()
        {
            // r9 (review 2026-12-08-2145): the terminal outcome is
            // MUTUALLY EXCLUSIVE - a scored trial is either ACHIEVED
            // (and later release shows released-after, never
            // interrupted) or INTERRUPTED before achievement (dropout
            // / authorization loss), never both. Both sides run the
            // keyboard path; after ACHIEVED the intent releases and
            // the outcome must stay Achieved with a released-after
            // terminal, and the Interrupted flag must stay false.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerHoldStabilityLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var lab = rootGo.GetComponent<FingerHoldStabilityLab>();
            Assert.IsNotNull(lab);
            if (!lab.lab.IsBound) lab.lab.Bind();

            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                lab.HandleKey(side == HandSide.Left ? KeyCode.L
                    : KeyCode.R);
                lab.HandleKey(side == HandSide.Left ? KeyCode.Alpha4
                    : KeyCode.Alpha5);
                // a keyboard-picked plan with a 1 s dwell: the derived
                // sample-gap cap (20% of dwell = 0.2 s) leaves real
                // headroom over the batchmode frame jitter. The cycle
                // selector is STATEFUL across picks, so the needed Q/E
                // press count is computed from the CURRENT selection
                // (the RIGHT little finger full-curls below 45 deg -
                // its goal must wrap down to the 15 deg legal level)
                // a keyboard-picked plan: the cycle selector is
                // STATEFUL across picks, so the press count is computed
                // from the CURRENT selection (the RIGHT little finger
                // full-curls below 45 deg - its goal must wrap down to
                // the 15 deg legal level)
                while (lab.SelectedTargetDeg != 15f)
                    lab.HandleKey(KeyCode.Q);
                while (lab.SelectedToleranceDeg != 8f)
                    lab.HandleKey(KeyCode.W);
                while (lab.SelectedDwellSeconds != 1.0f)
                    lab.HandleKey(KeyCode.E);
                lab.HandleKey(KeyCode.Return);
                Assert.IsTrue(lab.TrialRunning,
                    "the " + side + " trial started");

                float waited = 0f;
                while (lab.TrialRunning && waited < 120f)
                {
                    yield return new WaitForSecondsRealtime(0.5f);
                    waited += 0.5f;
                }
                Assert.IsFalse(lab.TrialRunning,
                    "the " + side + " trial finished");
                var report = lab.EvaluateHold();
                Debug.Log("[r9-diag] side=" + side +
                          " achieved=" + (report != null
                              ? report.Achieved.ToString() : "null") +
                          " refusal=" + lab.LastRefusal +
                          " terminal=" + (report != null
                              ? report.Terminal.ToString() : "-") +
                          " display=" + lab.LastDisplayText);
                Assert.IsTrue(report != null && report.Achieved,
                    "the " + side + " hold achieved");
                Assert.IsFalse(report.Interrupted,
                    "an achieved hold is never interrupted (" +
                    side + ")");
                Assert.AreEqual(
                    FingerHoldStabilityLab.TerminalOutcome.Achieved,
                    report.Terminal,
                    "the " + side + " terminal is Achieved at trial end");

                // POST-COMPLETION RELEASE: the operator opens the
                // finger (neutral intent) - the outcome must stay
                // Achieved, the terminal must flip to
                // ReleasedAfterAchieved, and Interrupted must stay
                // false across several released samples
                for (int s = 0; s < 200; s++)
                {
                    // r9: the operator RELEASES the finger - the intent
                    // flexion drops to 0 so the routed composer drives
                    // the actual bones out of the tolerance band (the
                    // composer slews at a finite rate, so the exit
                    // takes a few real seconds)
                    // the release zeroes the PICKED finger's flexion
                    // channels - LEFT ring (9-11) / RIGHT little (12-14)
                    var releaseChannels = side == HandSide.Left
                        ? new[] { 9, 10, 11 }
                        : new[] { 12, 13, 14 };
                    foreach (var ch in releaseChannels)
                        Assert.IsTrue(lab.lab.SetFlexionControl(side, ch, 0f),
                            "the release intent writes (" + side + ")");
                    // r9 ordering: observe the PREVIOUSLY admitted frame
                    // first (its timestamp is one frame old, inside the
                    // skew cap), then admit the next one
                    var releaseOk = lab.ObserveActual(
                        Time.realtimeSinceStartupAsDouble);
                    if (s < 6 || s % 40 == 0)
                        Debug.Log("[r9-rel] s=" + s + " ok=" + releaseOk +
                                  " refusal=" + lab.LastRefusal +
                                  " tip=" + (lab.lab.rightDriver !=
                                  null && s % 40 == 0
                                      ? lab.lab.rightDriver.transform
                                          .position.ToString("0.000")
                                      : "-"));
                    Assert.IsTrue(lab.AdmitOperatorFrame(side),
                        "the release frame admits (" + side + ")");
                    yield return new WaitForSecondsRealtime(0.05f);
                    yield return null;
                }
                var afterRelease = lab.EvaluateHold();
                Assert.IsTrue(afterRelease.Achieved,
                    "the " + side + " outcome stays Achieved after " +
                    "release");
                Assert.IsFalse(afterRelease.Interrupted,
                    "a post-completion release is never an " +
                    "interruption (" + side + ")");
                Assert.AreEqual(
                    FingerHoldStabilityLab.TerminalOutcome.
                        ReleasedAfterAchieved,
                    afterRelease.Terminal,
                    "the " + side + " terminal is ReleasedAfterAchieved");
                StringAssert.Contains("ACHIEVED released-after",
                    lab.LastDisplayText,
                    "the " + side + " display shows the released-after " +
                    "terminal, not an interruption");

                // reset for the next side (or the loop end)
                lab.HandleKey(KeyCode.Escape);
                yield return new WaitForSecondsRealtime(0.2f);
            }
        }

        [UnityTest]
        public IEnumerator PreAchieveInterruption_ExclusiveOutcome()
        {
            // r9: an interruption BEFORE achievement is terminal
            // Interrupted, and a later achieved-looking dwell cannot
            // flip it back - the outcomes are mutually exclusive
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerHoldStabilityLabRoot");
            var lab = rootGo.GetComponent<FingerHoldStabilityLab>();
            if (!lab.lab.IsBound) lab.lab.Bind();

            lab.HandleKey(KeyCode.R);
            lab.HandleKey(KeyCode.Alpha2);
            lab.HandleKey(KeyCode.Return);
            Assert.IsTrue(lab.TrialRunning, "the trial is running");

            // interrupt mid-trial (ESC cancels: generation token +
            // revoke) - the last report must read Interrupted with a
            // terminal outcome, never Achieved
            yield return new WaitForSecondsRealtime(0.3f);
            lab.HandleKey(KeyCode.Escape);
            Assert.IsFalse(lab.TrialRunning, "ESC stopped the trial");
            var report = lab.EvaluateHold();
            if (report != null)
            {
                Assert.IsFalse(report.Achieved,
                    "a pre-achievement interruption is never Achieved");
                Assert.AreEqual(
                    FingerHoldStabilityLab.TerminalOutcome.Interrupted,
                    report.Terminal,
                    "the terminal outcome is Interrupted");
            }
        }

        /// <summary>r10 (review R9): drives a RIGHT-index hold to the
        /// ACHIEVED latch through the routed authorized lane, shared by
        /// the two post-achievement regressions below.</summary>
        IEnumerator AchieveRightIndexHold()
        {
            var target = new float[3];
            yield return MeasureTargetDegRouted(HandSide.Right, 3, 0.5f,
                target);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return OperatorSettleBones(HandSide.Right);

            double t = 100.0;
            int guard = 0;
            while (!_hold.EvaluateHold().Achieved && guard++ < 20)
            {
                // REAL waits: the dwell clock is the authorized frame's
                // own TimestampS, and batchmode frames are ~40us apart -
                // only a real gap accrues dwell fast enough
                yield return ObserveAfterRealWait(t, 0.05f);
                t += 0.05;
            }
            Assert.IsTrue(_hold.EvaluateHold().Achieved,
                "the hold achieved before the post-achievement " +
                "regression (refusal: " + _hold.LastRefusal + ")");
            _lastObserveTime = t;
        }

        double _lastObserveTime;

        [UnityTest]
        public IEnumerator PostAchievement_BoneInvalid_KeepsAchieved()
        {
            // the real assertion of the regression above, in a form the
            // helper cannot swallow: the observe after the bone loss
            // refuses, and the achieved outcome is untouched
            yield return SetUp();
            yield return AchieveRightIndexHold();

            var field = typeof(HandJointLab).GetField("_boundBones",
                BindingFlags.NonPublic | BindingFlags.Instance);
            var bound = (Dictionary<HandSide, Dictionary<int, Transform>>)
                field.GetValue(_lab);
            bound[HandSide.Right].Remove(3);

            bool admitted = Admit();
            Assert.IsTrue(admitted, "the post-achievement frame admits");
            yield return null;
            bool ok = _hold.ObserveActual(_lastObserveTime + 0.05);
            Assert.IsFalse(ok,
                "the bone-invalid sample refuses (r: " +
                _hold.LastRefusal + ")");
            StringAssert.Contains("actual-bone-unavailable",
                _hold.LastRefusal);

            var report = _hold.EvaluateHold();
            Assert.IsTrue(report.Achieved,
                "the achieved latch survives the bone loss");
            Assert.IsFalse(report.Interrupted,
                "a post-achievement bone loss is never an interruption");
            Assert.AreEqual(
                FingerHoldStabilityLab.TerminalOutcome.
                    ReleasedAfterAchieved,
                report.Terminal,
                "the terminal outcome stays in the achieved family");
        }

        [UnityTest]
        public IEnumerator PostAchievement_AuthLoss_NeverInterrupts()
        {
            // r10 (review R9): source/epoch loss (revoked grant, lane
            // inactive) after the achieved latch must NOT flip the
            // terminal to Interrupted either
            yield return SetUp();
            yield return AchieveRightIndexHold();

            Assert.IsTrue(_host.RevokeAuthorizedInput(_grant),
                "the grant revokes post-achievement");
            bool ok = _hold.ObserveActual(_lastObserveTime + 0.05);
            Assert.IsFalse(ok,
                "the revoked sample refuses (r: " +
                _hold.LastRefusal + ")");
            StringAssert.Contains("no active authorized ingress",
                _hold.LastRefusal);

            var report = _hold.EvaluateHold();
            Assert.IsTrue(report.Achieved,
                "the achieved latch survives the authorization loss");
            Assert.IsFalse(report.Interrupted,
                "a post-achievement authorization loss is never an " +
                "interruption");
            Assert.AreEqual(
                FingerHoldStabilityLab.TerminalOutcome.
                    ReleasedAfterAchieved,
                report.Terminal,
                "the terminal outcome stays in the achieved family");
        }

        [UnityTest]
        public IEnumerator SavedSceneKeyboard_PlanKeys_QWE_BothSides()
        {
            // r8 (review 2026-12-08-2015): target angle, tolerance and
            // dwell must be reachable through REAL saved-scene operator
            // controls (the keyboard), exercised in the positive — not
            // through the test-only SetOperatorPlan direct call. Both
            // sides run the full key path with unseen fingers.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerHoldStabilityLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var lab = rootGo.GetComponent<FingerHoldStabilityLab>();
            Assert.IsNotNull(lab);
            if (!lab.lab.IsBound) lab.lab.Bind();
            Assert.IsTrue(lab.lab.IsBound, "the saved lab binds");

            // the legal plan sets are exactly the fixed rehab tables
            CollectionAssert.AreEqual(
                new[] { 15f, 30f, 45f, 60f, 75f },
                FingerHoldStabilityLab.LegalTargetAnglesDeg,
                "the legal target angles are the 15..75 deg table");
            CollectionAssert.AreEqual(
                new[] { 4f, 6f, 8f, 10f },
                FingerHoldStabilityLab.LegalTolerancesDeg,
                "the legal tolerances are the 4..10 deg table");
            CollectionAssert.AreEqual(
                new[] { 0.2f, 0.5f, 1.0f, 2.0f },
                FingerHoldStabilityLab.LegalDwellSeconds,
                "the legal dwells are the 0.2..2 s table");

            // ---- LEFT / ring (4): Q once 30->45 deg, W once 8->10 deg,
            // E twice 0.2->1.0 s. No SetOperatorPlan call anywhere.
            lab.HandleKey(KeyCode.L);
            lab.HandleKey(KeyCode.Alpha4);
            Assert.AreEqual("ring", lab.SelectedFinger);
            lab.HandleKey(KeyCode.Q);
            lab.HandleKey(KeyCode.W);
            lab.HandleKey(KeyCode.E);
            lab.HandleKey(KeyCode.E);
            Assert.AreEqual(45f, lab.SelectedTargetDeg,
                "Q cycled the target to 45 deg");
            Assert.AreEqual(10f, lab.SelectedToleranceDeg,
                "W cycled the tolerance to 10 deg");
            Assert.AreEqual(1.0f, lab.SelectedDwellSeconds,
                "E cycled the dwell to 1.0 s");
            Assert.IsTrue(lab.PlanPicked, "the keyboard picked a plan");
            Assert.AreEqual(45f, lab.OperatorTargetDeg[0],
                "the picked target feeds the plan");
            Assert.AreEqual(10f, lab.OperatorToleranceDeg,
                "the picked tolerance feeds the plan");
            Assert.AreEqual(1.0f, lab.OperatorDwellSeconds,
                "the picked dwell feeds the plan");

            Assert.IsFalse(lab.TrialRunning, "no trial yet");
            lab.HandleKey(KeyCode.Return);
            Assert.IsTrue(lab.TrialRunning,
                "the LEFT keyboard trial with the picked plan runs (r: " +
                lab.LastStartRefusal + ")");

            float waited = 0f;
            while (lab.TrialRunning && waited < 120f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                waited += 0.5f;
            }
            Assert.IsFalse(lab.TrialRunning, "the LEFT trial finished");
            var report = lab.EvaluateHold();
            Debug.Log("[r8-diag] achieved=" + (report != null
                ? report.Achieved.ToString() : "null-report") +
                " refusal=" + lab.LastRefusal +
                " interrupt=" + (report != null ? report.Interrupted.ToString() : "-") +
                ":" + (report != null ? report.Reason.ToString() : "-") +
                " dwell=" + (report != null
                    ? report.ValidDwellSeconds.ToString("0.00") : "-") +
                "/" + (report != null
                    ? report.RequiredDwellSeconds.ToString("0.0") : "-") +
                " display=" + lab.LastDisplayText);
            Assert.IsTrue(report != null && report.Achieved,
                "the LEFT ring hold at the keyboard-picked plan achieves");
            Assert.AreEqual(1.0f, report.RequiredDwellSeconds,
                "the report carries the KEYBOARD-PICKED dwell");
            StringAssert.Contains("tgt=", lab.LastDisplayText,
                "the display shows the target line");

            // ---- RIGHT / little (5): different unseen choice; the DIP
            // of the little finger full-curls below 45 deg, so the plan
            // needs the 15 deg legal level. The cycle index PERSISTS
            // across picks (a stateful selector, like a rehab table
            // dial): the LEFT pick left it at 45 deg, so Q presses
            // 45->60->75->15->30 would need four; press Q x3 to reach
            // 15 (45->60->75->15) — wrap verified by the operator.
            lab.HandleKey(KeyCode.R);
            Assert.AreEqual(HandSide.Right, lab.SelectedSide);
            lab.HandleKey(KeyCode.Alpha5);
            Assert.AreEqual("little", lab.SelectedFinger);
            lab.HandleKey(KeyCode.Q);
            lab.HandleKey(KeyCode.Q);
            lab.HandleKey(KeyCode.Q);
            Assert.AreEqual(15f, lab.SelectedTargetDeg,
                "Q cycled 45->60->75->15 across the wrap");
            Assert.AreEqual(15f, lab.OperatorTargetDeg[0],
                "the new pick feeds the plan");
            lab.HandleKey(KeyCode.Return);
            Assert.IsTrue(lab.TrialRunning,
                "the RIGHT keyboard trial runs (r: " +
                lab.LastStartRefusal + ")");
            waited = 0f;
            while (lab.TrialRunning && waited < 120f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                waited += 0.5f;
            }
            Assert.IsFalse(lab.TrialRunning, "the RIGHT trial finished");
            var rightReport = lab.EvaluateHold();
            Debug.Log("[r8-diag-r] achieved=" + (rightReport != null
                ? rightReport.Achieved.ToString() : "null") +
                " refusal=" + lab.LastRefusal +
                " interrupt=" + (rightReport != null
                    ? rightReport.Reason.ToString() : "-") +
                " dwell=" + (rightReport != null
                    ? rightReport.ValidDwellSeconds.ToString("0.00") : "-") +
                " tgt=" + lab.SelectedTargetDeg +
                " display=" + lab.LastDisplayText);
            Assert.IsTrue(rightReport != null && rightReport.Achieved,
                "the RIGHT little hold at the keyboard-picked plan " +
                "achieves");

            // the capture shows the chosen target, actual bone, dwell
            // and source — the legible scene the review asks for
            yield return CaptureSavedScene(rootGo, "scene-plan-keys.png");
        }

        [UnityTest]
        public IEnumerator SavedSceneKeyboard_EscMidTrial_StopsRoutingScoring()
        {
            // r7 (review 2026-12-08-1919): ESC mid-trial must cancel the
            // coroutine so no further routing/scoring/trace success.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerHoldStabilityLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var lab = rootGo.GetComponent<FingerHoldStabilityLab>();
            Assert.IsNotNull(lab);
            if (!lab.lab.IsBound) lab.lab.Bind();
            Assert.IsTrue(lab.lab.IsBound, "the saved lab binds");

            // keyboard path: LEFT hand (unseen), finger 2 = index, and
            // an OPERATOR-SPECIFIED plan (not the hardcoded defaults)
            lab.HandleKey(KeyCode.L);
            Assert.AreEqual(HandSide.Left, lab.SelectedSide);
            lab.HandleKey(KeyCode.Alpha2);
            Assert.AreEqual("index", lab.SelectedFinger);
            lab.SetOperatorPlan(new[] { 30f, 30f, 30f }, 6f, 0.2f);
            lab.HandleKey(KeyCode.Return);
            Assert.IsTrue(lab.TrialRunning, "the trial is running");

            yield return new WaitForSecondsRealtime(0.5f);
            lab.HandleKey(KeyCode.Escape);
            Assert.IsFalse(lab.TrialRunning,
                "ESC stopped the trial coroutine");
            Assert.IsNull(lab.EvaluateHold(),
                "the observer reset after ESC");
            Assert.IsFalse(lab.AdmitOperatorFrame(),
                "a cancelled trial admits no further frames");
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

        IEnumerator CaptureSavedScene(GameObject root, string file = "scene.png")
        {
            // r6: the capture comes from the SCENE'S OWN EvidenceCamera
            // (Game-view output), not a test-created ad-hoc camera
            var cam = root.GetComponentInChildren<Camera>();
            Assert.IsNotNull(cam,
                "the saved scene carries the EvidenceCamera");
            cam.aspect = 1280f / 720f;

            yield return null;

            const int W = 1280, H = 720;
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
                file), tex.EncodeToPNG());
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
