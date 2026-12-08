// GLM-H17-137 PlayMode acceptance: the saved scene loads with BOTH real
// Elena hands; both targets are reached by REAL flexion commanded
// through the authorized MANUAL frames (r7, review v19: the router's
// composer is the UNIQUE production bone writer — no claim release, no
// reflection fixture, no joint seam); a frozen side, a swapped-hand
// probe and command-only changes can never score; the trace carries
// per-side path/endpoint/arrival-lag and the software-only provenance.
// No patient measurement anywhere.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class BimanualSpatialReachLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/BimanualSpatialReachLab.unity";

        BimanualSpatialReachLab _lab;
        HandJointLab _jointLab;

        // ---- r7 (review v19): the production authorized-input chain ------
        // The lab consumes the read-only per-side snapshot of a REAL
        // HandInputRouter whose EnsureDrivers CLAIMED the saved scene's
        // Elena drivers as exclusive control writers. The authorized
        // MANUAL frames' Controls20 are the ONLY bone writers (frame ->
        // composer -> ApplyRoutedControls on the claimed driver), so the
        // tip motion the lab measures is caused by the operator's
        // authorized commands themselves.
        // r8: the grant issuer IS the saved scene's own host; no fixture twin
        HandInputRouter _inputRouter;
        VirtualHandHost _inputHost;
        AuthorizedHandInputGrant _inputGrant;
        long _inputEpoch = 1;
        long _inputRevision;
        // r7: the current commanded controls per side (the frozen 20-
        // control contract). Frames carry THESE values; the seam's
        // stored-state mirroring is gone with the seam.
        readonly float[] _leftCmd = new float[20];
        readonly float[] _rightCmd = new float[20];

        // flexion channel 3 (index MCP) on the frozen control contract
        static readonly int IndexMcpControl =
            HandJointLab.FlexionControlIndices[3];

        IEnumerator ProvenanceFixture()
        {
            // r8 (review v22): the saved scene carries its OWN production
            // chain - the builder wired VirtualHandHost + HandInputRouter
            // over the REAL Elena instances, and the lab's inputRouter
            // reference is serialized in the scene. The test only issues
            // the operator's MANUAL grant and streams the authorized
            // frames; the router's EnsureDrivers claims the scene's own
            // drivers (the claim is never released) and the frames'
            // Controls20 are the only bone writers.
            var sceneRoot = GameObject.Find("BimanualSpatialReachLabRoot");
            var jointLab2 = sceneRoot.GetComponent<HandJointLab>();
            _inputRouter = sceneRoot.GetComponent<HandInputRouter>();
            Assert.That(_inputRouter, Is.Not.Null,
                "the saved scene carries its own HandInputRouter");
            _inputHost = sceneRoot.GetComponent<VirtualHandHost>();
            Assert.That(_inputHost, Is.Not.Null,
                "the saved scene carries its own VirtualHandHost");
            Assert.That(_inputHost.inputRouter, Is.EqualTo(_inputRouter),
                "the scene host is wired to the scene router");
            Assert.That(_lab.inputRouter, Is.EqualTo(_inputRouter),
                "the scene lab is wired to the scene router");
            // the serialized scene drivers may dangle ONLY if the builder
            // was not re-run; assert the live prefab instances exist
            Assert.That(jointLab2.leftDriver, Is.Not.Null,
                "the LEFT Elena driver exists in the saved scene");
            Assert.That(jointLab2.rightDriver, Is.Not.Null,
                "the RIGHT Elena driver exists in the saved scene");
            Assert.That(_lab.leftDriver, Is.Not.Null,
                "the scene lab left driver is serialized");
            Assert.That(_lab.rightDriver, Is.Not.Null,
                "the scene lab right driver is serialized");
            // the commanded stream starts at the frozen OPEN pose
            // (the Configure baseline); frames carry exactly these
            // values until a servo step raises the flexion channel
            for (int c = 0; c < 20; c++)
            {
                _leftCmd[c] = 0f;
                _rightCmd[c] = 0f;
            }
            _inputEpoch = 1;
            _inputRevision = 0;
            // r9: the scene's operator grant IS the fixture grant - a
            // second identity would demand a new epoch
            _inputGrant = _lab.OperatorGrant;
            Assert.IsNotNull(_inputGrant, "the scene grant exists");
            // both lanes live before the first sample; the submissions
            // drive EnsureDrivers to claim the scene's real Elena drivers
            SubmitBoth();
            Assert.That(_inputRouter.DriverFor(SeatedHandSide.Left),
                Is.Not.Null, "the router claimed the LEFT Elena driver");
            Assert.That(_inputRouter.DriverFor(SeatedHandSide.Right),
                Is.Not.Null, "the router claimed the RIGHT Elena driver");
            // let the composer FULLY converge both hands to the open
            // pose BEFORE any Configure captures its baseline — a
            // mid-flight baseline would read the settle drift as
            // movement evidence
            yield return Settle(0.8f);
            yield return null;
        }

        /// <summary>r7: submits BOTH sides' current commanded controls as
        /// fresh authorized MANUAL frames (revision and lane stamp
        /// advancing) — the production writer routes the latest commands
        /// and the lab consumes the router's snapshots. The side
        /// parameter is kept for call-site clarity; the stream is
        /// bilateral exactly like production's per-hand lanes.
        /// r9 (review v25): POSITIVE paths never call this - the saved
        /// scene's own operator layer submits the frames (the flag only
        /// keeps the NEGATIVE replay/stale paths alive).</summary>
        public static bool FixtureInputsAllowed = true;

        void PulseEdge(SeatedHandSide side)
        {
            if (!FixtureInputsAllowed) return;
            SubmitBoth();
        }

        void SubmitBoth()
        {
            SubmitLane(SeatedHandSide.Left, _leftCmd);
            SubmitLane(SeatedHandSide.Right, _rightCmd);
        }

        void SubmitLane(SeatedHandSide s, float[] controls)
        {
            // r9 (review v25): the fixture WRITES the scene's operator
            // command PROPERTIES - the scene's own Update layer rebuilds
            // and submits the authorized frames every tick, so there is
            // exactly ONE command source. Index-MCP rides the command
            // property (the scene layer overwrites that channel each
            // tick from the property); the other 19 channels stay zero.
            if (s == SeatedHandSide.Left)
                _lab.leftIndexFlexCommand = controls[IndexMcpControl];
            else
                _lab.rightIndexFlexCommand = controls[IndexMcpControl];
        }

        static double _pulseStamp = 100.0;

        /// <summary>r7: lets the router's composer converge toward the
        /// latest command. The lane freshness needs frames at short
        /// intervals, so the wait RE-ADMITS both lanes every slice
        /// (the OperatorSettleBones pattern proven on H17-139).</summary>
        IEnumerator Settle(float seconds)
        {
            for (float t = 0f; t < seconds; t += 0.05f)
            {
                if (FixtureInputsAllowed) SubmitBoth();
                yield return new WaitForSecondsRealtime(0.05f);
            }
        }

        void TeardownProvenanceFixture()
        {
            // r8: the chain is the SAVED SCENE's own host+router+hands -
            // the test never created or destroys them; the grant is
            // simply revoked so the next test starts fail-closed.
            if (_inputHost != null && _inputGrant != null)
                _inputHost.RevokeAuthorizedInput(_inputGrant);
            _inputRouter = null;
            _inputGrant = null;
            if (_lab != null)
            {
                _lab.inputRouter = _lab.inputRouter; // scene-owned, keep
            }
        }

        IEnumerator LoadScene()
        {
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var root = GameObject.Find("BimanualSpatialReachLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<BimanualSpatialReachLab>();
            Assert.IsNotNull(_lab, "the bimanual lab component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            Assert.IsNotNull(_jointLab, "the accepted joint lab exists");
            if (!_jointLab.IsBound) _jointLab.Bind();
            Assert.IsNotNull(_lab.leftTarget, "the left target exists");
            Assert.IsNotNull(_lab.rightTarget, "the right target exists");
            yield return ProvenanceFixture();
            Debug.Log("[r2-diag] L-bones=[" + _lab.DiagIndexBones(HandSide.Left) +
                "] R-bones=[" + _lab.DiagIndexBones(HandSide.Right) + "]");
            yield return null;
        }

        /// <summary>r7 REAL reach: the flexion command rides the
        /// authorized MANUAL frames alone — the router's composer is the
        /// only bone writer (no seam). The servo admits fresh frames
        /// with a walking command until the REAL routed tip settles
        /// inside the radius; the marker sits at the half-flex tip pose
        /// of the side's index through the task-owned resolver.</summary>
        IEnumerator ReachSide(HandSide side)
        {
            yield return ReachSideInternal(side, fixtureDriven: true);
        }

        /// <summary>r9: sets the saved scene's OWN operator flexion
        /// command; the scene Update layer submits the authorized
        /// frames - the test never touches the input path.</summary>
        void SetOperatorFlex(HandSide side, float value)
        {
            if (side == HandSide.Left)
                _lab.leftIndexFlexCommand = value;
            else
                _lab.rightIndexFlexCommand = value;
        }

        /// <summary>r9 (review v25): the SCENE-DRIVEN reach - the test
        /// never submits a hand input; it only sets the saved scene's
        /// OWN operator flexion commands and the scene's Update layer
        /// submits the authorized frames, samples and evaluates.</summary>
        IEnumerator ReachSideSceneDriven(HandSide side)
        {
            yield return ReachSideInternal(side, fixtureDriven: false);
        }

        IEnumerator ReachSideInternal(HandSide side, bool fixtureDriven)
        {
            var cmd = fixtureDriven
                ? (side == HandSide.Left ? _leftCmd : _rightCmd)
                : null;
            // r8 (review v22): the target is placed INDEPENDENTLY at an
            // UNSEEN position BEFORE any servoing - never snapped onto
            // the tip and never relocated during the reach. The station
            // sits 1.5 cm along the tip's MEASURED flexion direction
            // (the R8DIAG sweep: rising index-MCP flexion carries the
            // tip outboard along ±X at constant height), so the servo's
            // single flexion DOF genuinely carries the tip onto it.
            Transform marker = side == HandSide.Left
                ? _lab.leftTarget : _lab.rightTarget;
            Vector3 tipNow = _lab.TipPosition(side);
            Vector3 tipStart = tipNow;
            // probe the flexion direction empirically: one light bend,
            // read the tip delta, return to open - the sweep direction
            // of THIS side's arc, measured, never assumed
            var probe = fixtureDriven
                ? (side == HandSide.Left ? _leftCmd : _rightCmd)
                : null;
            if (fixtureDriven) probe[IndexMcpControl] = 0.3f;
            else SetOperatorFlex(side, 0.3f);
            yield return Settle(1.2f);
            Vector3 bent = _lab.TipPosition(side);
            if (fixtureDriven) probe[IndexMcpControl] = 0f;
            else SetOperatorFlex(side, 0f);
            yield return Settle(1.2f);
            Vector3 flexDir = bent - tipNow;
            flexDir.y = 0f;
            flexDir = flexDir.sqrMagnitude > 1e-8f
                ? flexDir.normalized : Vector3.right;
            marker.position = tipNow + flexDir * 0.015f;
            yield return Settle(0.2f);

            // the servo walks the index-MCP command through the
            // authorized frames; the router's composer is the only bone
            // writer and the lab reads the REAL tip back. Closed-loop on
            // the tip-to-TARGET distance (the target never moves now).
            bool inside = false;
            float value = 0f;
            float prevDist = float.MaxValue;
            float bestDist = float.MaxValue;
            float bestValue = 0f;
            for (int i = 0; i < 400 && !inside; i++)
            {
                if (fixtureDriven)
                {
                    cmd[IndexMcpControl] = Mathf.Clamp01(value);
                    SubmitBoth();
                }
                else
                {
                    SetOperatorFlex(side, Mathf.Clamp01(value));
                }
                yield return new WaitForSecondsRealtime(0.05f);
                float dist = Vector3.Distance(_lab.TipPosition(side),
                    marker.position);
                inside = dist <= 0.010f; // deep entry: boundary jitter at
                                         // the 12 mm band edge cannot later
                                         // pull the tip back out
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestValue = value; // r8: remember the closest command
                }
                if (!inside)
                {
                    value += dist < prevDist ? 0.02f : -0.02f;
                    if (value < 0f) value = 0f;
                    if (value > 1f) value = 1f;
                    prevDist = dist;
                }
            }
            if (!inside && bestDist <= 0.010f)
            {
                // the walk visited the band but stepped past it: settle
                // the command back on the best station observed
                if (fixtureDriven)
                {
                    cmd[IndexMcpControl] = Mathf.Clamp01(bestValue);
                    SubmitBoth();
                }
                else
                {
                    SetOperatorFlex(side, Mathf.Clamp01(bestValue));
                }
                yield return new WaitForSecondsRealtime(0.1f);
                inside = Vector3.Distance(_lab.TipPosition(side),
                    marker.position) <= 0.010f;
            }
            Assert.IsTrue(inside, side + " tip reached the independently "
                + "placed unseen target by real motion; target=" +
                marker.position.ToString("F4") + " tipNow=" +
                _lab.TipPosition(side).ToString("F4") + " tipStart=" +
                tipStart.ToString("F4") + " bestDist=" +
                bestDist.ToString("F4"));
        }

        /// <summary>Extracts a numeric trace field's value as text.</summary>
        static string Extract(string trace, string field)
        {
            int i = trace.IndexOf("\"" + field + "\": ");
            Assert.That(i, Is.GreaterThanOrEqualTo(0),
                field + " present in the trace");
            int start = i + field.Length + 4;
            int e = trace.IndexOfAny(new[] { ',', '}' }, start);
            return trace.Substring(start, e - start).Trim();
        }

        [UnityTest]
        public IEnumerator SynchronousReach_SceneDriven_NoFixtureInputs()
        {
            // r9 (review v25): the POSITIVE reach runs entirely on the
            // saved scene's own operator layer - the test sets only the
            // scene's flexion command PROPERTIES and the scene's Update
            // submits the authorized frames, samples and evaluates.
            // NO fixture-originated hand input is allowed on this path.
            FixtureInputsAllowed = false;
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("sync-scene-driven"));
            Assert.IsTrue(_lab.OperatorDriveActive,
                "the scene operator lane holds its own MANUAL grant");
            yield return ReachSideSceneDriven(HandSide.Right);
            yield return ReachSideSceneDriven(HandSide.Left);
            bool scored = false;
            for (int i = 0; i < 2000 && !scored; i++)
            {
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            FixtureInputsAllowed = true;
            Assert.IsTrue(scored, "the scene-driven synchronous reach " +
                "scores with NO fixture inputs (refusal: " +
                _lab.LastRefusal + ")");
            string trace = _lab.ExportTrace();
            StringAssert.Contains("\"scored\": true", trace);
        }

        [UnityTest]
        public IEnumerator SynchronousReach_BothSides_Scores()
        {
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("sync-trial"));
            yield return ReachSide(HandSide.Right);
            yield return ReachSide(HandSide.Left);
            // r2: the verdict needs the shared DWELL WINDOW (0.10 s of
            // both tips in band together) — hold long enough in batch
            bool scored = false;
            for (int i = 0; i < 2000 && !scored; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsTrue(scored, "the synchronous reach scores (refusal: " +
                _lab.LastRefusal + ")");
            Assert.That(_lab.DwellSecondsAccumulated,
                Is.GreaterThanOrEqualTo(
                    BimanualSpatialReachLab.DwellSecondsRequired),
                "the dwell window completed");
            string trace = _lab.ExportTrace();
            StringAssert.Contains("\"scored\": true", trace);
            StringAssert.Contains("softwareOutput", trace);
            StringAssert.Contains("no human ROM", trace);
        }

        [UnityTest]
        public IEnumerator Synchronous_RequiresSimultaneousDwell()
        {
            // r2 review v4: sequential one-hand-at-a-time arrivals must
            // NEVER score synchronous — the verdict needs the shared
            // dwell window, not two independent latches
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("seq-no-overlap"));
            // RIGHT reaches; LEFT only nudges (movement evidence, but
            // never inside its band)
            yield return ReachSide(HandSide.Right);
            _leftCmd[IndexMcpControl] = 0.55f;
            yield return Settle(0.6f);
            // the operator drags the RIGHT target away: the right leaves
            // its band (relocation also resets the entry state)
            _lab.rightTarget.position += new Vector3(0f, 0.05f, 0f);
            yield return new WaitForSecondsRealtime(0.3f);
            // NOW the left hand reaches — but the right is out
            yield return ReachSide(HandSide.Left);
            bool scored = false;
            for (int i = 0; i < 800 && !scored; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsFalse(scored,
                "one hand out of band: the dwell can never complete");
            StringAssert.Contains("synchronous", _lab.LastRefusal);
            StringAssert.Contains("dwell=0.000", _lab.LastRefusal);

            // the operator brings the right target back onto the right
            // tip: BOTH tips share the window and the dwell completes
            _lab.rightTarget.position = _lab.TipPosition(HandSide.Right);
            bool scored2 = false;
            for (int i = 0; i < 2000 && !scored2; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                if (_lab.SampleActualOutput())
                    scored2 = _lab.Evaluate();
                yield return null;
            }
            Assert.IsTrue(scored2,
                "the dwell completes once both tips share the window " +
                "(refusal: " + _lab.LastRefusal + ")");
        }

        [UnityTest]
        public IEnumerator CrossedHands_MappingIsLive()
        {
            // r2 review v4: TrySwapHands must actually reassign which
            // hand is measured against which marker
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Alternating);
            Assert.IsTrue(_lab.Configure("crossed"));
            // both hands flex for real (movement evidence)
            _rightCmd[IndexMcpControl] = 0.5f;
            yield return Settle(1.2f);
            _leftCmd[IndexMcpControl] = 0.5f;
            yield return Settle(1.2f);
            // cross the markers: the LEFT marker at the RIGHT tip, and
            // vice versa (the operator's crossing setup)
            _lab.leftTarget.position = _lab.TipPosition(HandSide.Right);
            _lab.rightTarget.position = _lab.TipPosition(HandSide.Left);
            yield return new WaitForSecondsRealtime(0.3f);
            // UNCROSSED control: each hand vs the OTHER hand's marker
            // (far) — nothing arrives
            PulseEdge(SeatedHandSide.Right);
            Assert.IsTrue(_lab.SampleActualOutput());
            Assert.IsFalse(_lab.RightArrived,
                "uncrossed: the right hand is measured against the " +
                "right marker (far away)");
            Assert.IsFalse(_lab.LeftArrived,
                "uncrossed: the left hand is measured against the " +
                "left marker (far away)");
            // crossing: each hand is now measured against the marker at
            // ITS current pose — both arrive in one sample
            Assert.IsTrue(_lab.TrySwapHands(), "the swap is accepted");
            PulseEdge(SeatedHandSide.Right);
            Assert.IsTrue(_lab.SampleActualOutput());
            Assert.IsTrue(_lab.RightArrived,
                "crossed: the right hand is measured against the " +
                "LEFT marker");
            Assert.IsTrue(_lab.LeftArrived,
                "crossed: the left hand is measured against the " +
                "RIGHT marker");
            Assert.IsTrue(_lab.Evaluate(),
                "the crossed trial scores (refusal: " +
                _lab.LastRefusal + ")");
            StringAssert.Contains("\"leftTargetFor\": \"Right\"",
                _lab.ExportTrace());
        }

        [UnityTest]
        public IEnumerator StaleGap_AndDuplicateTimestamp_FailClosed()
        {
            // r2 review v4: source freshness — duplicate timestamps and
            // stale sample gaps fail closed (test-only clock seam)
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Alternating);
            Assert.IsTrue(_lab.Configure("clock"));
            // both markers far from both tips: no in-band, no contact
            _lab.leftTarget.position = new Vector3(0.4f, 0.4f, 0.4f);
            _lab.rightTarget.position = new Vector3(-0.4f, -0.4f, -0.4f);
            double fake = 1000.0;
            BimanualSpatialReachLab.ClockOverrideForTest = () => fake;
            // r3: the provenance edge is INJECTED through the
            // deterministic override seam and stays latched, so the
            // consecutive sample hits the lab's own consumption LEDGER
            // (same side+stamp -> typed duplicate)
            _lab.provenanceEdgeOverride = new HandGestureEvent
            {
                type = HandGestureType.GraspStart,
                side = SeatedHandSide.Right,
                confidence = 1f,
                timestamp = 999.0,
            };
            Assert.IsTrue(_lab.SampleActualOutput(), "the first sample");
            _lab.provenanceEdgeOverride = new HandGestureEvent
            {
                type = HandGestureType.GraspStart,
                side = SeatedHandSide.Right,
                confidence = 1f,
                timestamp = 999.0,
            };
            Assert.IsFalse(_lab.SampleActualOutput(),
                "the same edge frame is consumed exactly once");
            StringAssert.Contains("provenance-duplicate-edge",
                _lab.LastRefusal);
            fake = 1010.0; // a 10 s gap: beyond MaxSampleAgeS
            // a FRESH edge on a new frame still hits the stale gate
            _lab.provenanceEdgeOverride = new HandGestureEvent
            {
                type = HandGestureType.GraspStart,
                side = SeatedHandSide.Right,
                confidence = 1f,
                timestamp = 1009.5,
            };
            Assert.IsFalse(_lab.SampleActualOutput(),
                "the stale gap is refused");
            StringAssert.Contains("stale-sample-gap", _lab.LastRefusal);
            fake = 1010.5;
            _lab.provenanceEdgeOverride = new HandGestureEvent
            {
                type = HandGestureType.GraspStart,
                side = SeatedHandSide.Right,
                confidence = 1f,
                timestamp = 1010.2,
            };
            Assert.IsTrue(_lab.SampleActualOutput(),
                "sampling resumes after the reset");
            Assert.AreEqual(2, _lab.SampleCount,
                "refused samples never count");
            Assert.AreEqual(0, _lab.WrongSideContacts,
                "no wrong-side contact occurred in this scenario");
            BimanualSpatialReachLab.ClockOverrideForTest = null;
        }

        [TearDown]
        public void TearDownClock()
        {
            BimanualSpatialReachLab.ClockOverrideForTest = null;
            TeardownProvenanceFixture();
        }

        [UnityTest]
        public IEnumerator AlternatingReach_EitherOrder_LagReported()
        {
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Alternating);
            Assert.IsTrue(_lab.Configure("alt-trial"));
            // RIGHT first, then LEFT (one valid order of the two)
            yield return ReachSide(HandSide.Right);
            yield return new WaitForSecondsRealtime(0.3f);
            yield return ReachSide(HandSide.Left);

            bool scored = false;
            for (int i = 0; i < 200 && !scored; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsTrue(scored, "the alternating reach scores (refusal: " +
                _lab.LastRefusal + ")");
            StringAssert.Contains("arrivalLagS",
                _lab.ExportTrace());
        }

        [UnityTest]
        public IEnumerator OneFrozenSide_CannotScore()
        {
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("frozen-left"));
            // the RIGHT hand reaches; the LEFT hand stays FROZEN
            yield return ReachSide(HandSide.Right);
            bool scored = false;
            for (int i = 0; i < 100 && !scored; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsFalse(scored, "a frozen left side can never score");
            // r2/r7: the movement-evidence gate fires FIRST — a frozen
            // hand refuses regardless of any radius/dwell state
            StringAssert.Contains("no movement evidence", _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
            _lab.leftTarget.position = _lab.TipPosition(HandSide.Left);
            yield return Settle(0.3f);
            PulseEdge(SeatedHandSide.Right);
            Assert.IsTrue(_lab.SampleActualOutput());
            Assert.IsFalse(_lab.Evaluate(),
                "the frozen left tip still refuses (no movement evidence)");
            StringAssert.Contains("LEFT tip has no movement evidence",
                _lab.LastRefusal);
        }

        [UnityTest]
        public IEnumerator CommandOnly_Change_CannotScore()
        {
            // command-only negative: flex commands change with NO actual
            // tip motion (the driver is driven but the markers stay far
            // away) — path evidence stays below the gate
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("command-only"));
            _lab.leftTarget.position = new Vector3(0.4f, 0.4f, 0.4f);
            _lab.rightTarget.position = new Vector3(-0.4f, -0.4f, -0.4f);
            for (int v = 0; v <= 10; v++)
            {
                _rightCmd[IndexMcpControl] = v / 10f;
                _leftCmd[IndexMcpControl] = v / 10f;
                SubmitBoth();
                yield return new WaitForSecondsRealtime(0.05f);
            }
            PulseEdge(SeatedHandSide.Right);
            Assert.IsTrue(_lab.SampleActualOutput());
            Assert.IsFalse(_lab.Evaluate(),
                "markers far from both tips never score");
            StringAssert.Contains("must be in their radii",
                _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
        }

        // ---- r3 (review v7): provenance + departure negatives -----------

        [UnityTest]
        public IEnumerator NoRouter_FailsClosed_Typed()
        {
            // r8: the saved scene OWNS the chain, so the negative
            // detaches the lab from the scene router (the wiring the
            // lab reads) - the lab must refuse with a typed provenance
            // refusal, never self-authorize a sample
            yield return LoadScene();
            TeardownProvenanceFixture(); // revoke the grant
            // r8: DESTROY the scene host COMPONENT (the root GameObject
            // carries the whole lab) - the lab's FindObjectOfType
            // fallback would otherwise resurrect the wire from the live
            // component and the negative would degrade to no-edge
            Object.Destroy(_inputHost);
            _inputHost = null;
            _lab.inputRouter = null; // detach the scene wiring
            yield return null; // let any stray host Update tick
            Assert.IsTrue(_lab.Configure("no-router"));
            Assert.IsFalse(_lab.SampleActualOutput(),
                "a sample without an accepted router chain is refused");
            StringAssert.Contains("provenance-router-missing",
                _lab.LastRefusal);
            Assert.AreEqual(0, _lab.SampleCount, "nothing was sampled");
        }

        [UnityTest]
        public IEnumerator NoLiveEdge_FailsClosed_Typed()
        {
            // a router chain with NO live GraspStart edge -> refused
            yield return LoadScene();
            Assert.IsTrue(_lab.Configure("no-edge"));
            // r7: with the production snapshot chain the "no live edge"
            // case is an INACTIVE authorized lane — revoking the grant
            // (the host's fail-closed path) is the typed refusal source
            _inputHost.RevokeAuthorizedInput(_inputGrant);
            _inputGrant = null;
            Assert.IsFalse(_lab.SampleActualOutput(),
                "a sample without a live accepted edge is refused");
            StringAssert.Contains("provenance-no-accepted-edge",
                _lab.LastRefusal);
            Assert.AreEqual(0, _lab.SampleCount, "nothing was sampled");
        }

        [UnityTest]
        public IEnumerator Departure_DecaysVerdict_ReestablishDwell()
        {
            // r3 review v7: after the verdict lands, ONE hand departing
            // its band must clear the met-verdict AND the trial latch;
            // Evaluate refuses until the full dwell re-establishes
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("departure"));
            yield return ReachSide(HandSide.Right);
            yield return ReachSide(HandSide.Left);
            bool scored = false;
            for (int i = 0; i < 2000 && !scored; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsTrue(scored, "the first window completes");
            Assert.IsTrue(_lab.Scored, "the verdict is latched");

            // the LEFT hand departs its band by REAL motion to a NEW
            // pose (never back to the Configure pose: the realtime
            // movement gate compares against the Configure-time tip);
            // the departed command rides the authorized lane so the
            // router keeps writing the flexed pose
            _leftCmd[IndexMcpControl] = 0.75f;
            yield return Settle(0.5f);
            bool scoredAfter = true;
            for (int i = 0; i < 50; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                bool sampled = _lab.SampleActualOutput();
                if (sampled)
                    scoredAfter &= _lab.Evaluate();
                yield return null;
            }
            Assert.IsFalse(_lab.Scored,
                "the verdict DECAYED after departure");
            Assert.IsFalse(scoredAfter,
                "Evaluate refuses while a hand is out of its band");
            StringAssert.Contains("synchronous", _lab.LastRefusal);

            // re-establish the window: servo the left tip back inside
            yield return ReachSide(HandSide.Left);
            bool scored2 = false;
            for (int i = 0; i < 2000 && !scored2; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                if (_lab.SampleActualOutput())
                    scored2 = _lab.Evaluate();
                yield return null;
            }
            Assert.IsTrue(scored2,
                "the dwell re-establishes and scores again (refusal: " +
                _lab.LastRefusal + ")");
        }

        [UnityTest]
        public IEnumerator OneEdge_AuthorizesOneSample_TraceCarriesProvenance()
        {
            // r7: the sample's provenance is the ROUTER's own snapshot —
            // with both lanes live the lab picks the alternating side
            // (the ledger's other side), records it in the trace, and a
            // REVOKED grant reproduces the one-edge-one-sample
            // consumption semantics fail-closed
            yield return LoadScene();
            Assert.IsTrue(_lab.Configure("edge-once"));
            Assert.IsTrue(_lab.SampleActualOutput(),
                "the first sample consumes the live lane");
            Assert.AreEqual(SeatedHandSide.Left.ToString(),
                Extract(_lab.ExportTrace(), "provenanceEdgeSide").Trim('"'),
                "the trace records the consumed edge's side (the fresh "
                + "left lane is sampled first)");
            _inputHost.RevokeAuthorizedInput(_inputGrant);
            _inputGrant = null;
            Assert.IsFalse(_lab.SampleActualOutput(),
                "a revoked lane cannot authorize a second sample");
            StringAssert.Contains("provenance-no-accepted-edge",
                _lab.LastRefusal);
        }

        [UnityTest]
        public IEnumerator SavedScene_Status_Trace_Screenshot()
        {
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("evidence"));
            yield return ReachSide(HandSide.Right);
            yield return ReachSide(HandSide.Left);
            bool scored = false;
            for (int i = 0; i < 2000 && !scored; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsTrue(scored);

            var screen = GameObject.Find(
                "BimanualSpatialReachLabRoot/StatusScreen");
            Assert.IsNotNull(screen, "the saved scene has a status screen");
            var mesh = screen.GetComponent<TextMesh>();
            Assert.IsNotNull(mesh);
            yield return null; // one lab Update refresh
            StringAssert.Contains("BIMANUAL SPATIAL REACH", mesh.text);
            StringAssert.Contains("scored=YES", mesh.text);
            StringAssert.Contains("software output only", mesh.text);

            string trace = _lab.ExportTrace();
            StringAssert.Contains("leftPathM", trace);
            StringAssert.Contains("rightPathM", trace);
            StringAssert.Contains("arrivalLagS", trace);
            // r2 review v4: the trace retains the actual per-side tip
            // positions, the derived source, distances, dwell, sample
            // count/timestamps and wrong-side contacts
            StringAssert.Contains("leftTipM", trace);
            StringAssert.Contains("rightTipM", trace);
            StringAssert.Contains("\"source\": \"MANUAL actual-bone\"",
                trace);
            StringAssert.Contains("leftDistM", trace);
            StringAssert.Contains("rightDistM", trace);
            StringAssert.Contains("dwellS", trace);
            StringAssert.Contains("sampleCount", trace);
            StringAssert.Contains("firstSampleS", trace);
            StringAssert.Contains("lastSampleS", trace);
            StringAssert.Contains("wrongSideContacts", trace);
            StringAssert.Contains("\"scored\": true", trace);

            // the machine trace is self-consistent: the sample timestamps
            // are ordered (no Newtonsoft dependency — parse the two
            // numeric fields directly)
            double firstS = double.Parse(Extract(trace, "firstSampleS"),
                System.Globalization.CultureInfo.InvariantCulture);
            double lastS = double.Parse(Extract(trace, "lastSampleS"),
                System.Globalization.CultureInfo.InvariantCulture);
            Assert.That(lastS, Is.GreaterThanOrEqualTo(firstS),
                "the sample timestamps are ordered");

            RenderSettings.ambientMode =
                UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f, 1f);
            var cam = Camera.main;
            Assert.IsNotNull(cam, "the saved scene has a camera");
            int w = 1024, h = 640;
            var rt = RenderTexture.GetTemporary(w, h, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            cam.targetTexture = null;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-137");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "r2-scene.png"), tex.EncodeToPNG());
            Object.Destroy(tex);

            var verify = new Texture2D(2, 2);
            verify.LoadImage(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(dir, "r2-scene.png")));
            var pixels = verify.GetPixels();
            int leftHits = 0, rightHits = 0;
            for (int y = 0; y < verify.height; y += 4)
                for (int x = 0; x < verify.width; x += 4)
                {
                    var c = pixels[y * verify.width + x];
                    float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                    if (lum > 0.15f)
                    {
                        if (x < verify.width / 2) leftHits++;
                        else rightHits++;
                    }
                }
            Assert.That(leftHits, Is.GreaterThan(10),
                "the left half shows the left hand");
            Assert.That(rightHits, Is.GreaterThan(10),
                "the right half shows the right hand");
            Object.Destroy(verify);
        }
    }
}
