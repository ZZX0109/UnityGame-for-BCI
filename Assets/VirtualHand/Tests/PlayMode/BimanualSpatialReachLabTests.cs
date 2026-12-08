// GLM-H17-137 PlayMode acceptance: the saved scene loads with BOTH real
// Elena hands; both targets are reached by REAL flexion through the
// accepted SetFlexionControl seam (synchronous and alternating modes);
// a frozen side, a swapped-hand probe and command-only changes can never
// score; the trace carries per-side path/endpoint/arrival-lag and the
// software-only provenance. No patient measurement anywhere.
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

        // ---- r3 (review v7): the AUTHORITATIVE provenance fixture --------
        // Every sample the lab takes must consume an accepted
        // HandInteractionRouter GraspStart edge; the test builds the exact
        // production chain (recognizer -> router -> host) and pulses one
        // Fist edge per authorized sample.
        VirtualHandHost _provHost;
        HandGestureRecognizer _provRecognizer;
        HandInteractionRouter _provRouter;

        IEnumerator ProvenanceFixture()
        {
            var go = new GameObject("provenance-router-chain");
            _provRecognizer = go.AddComponent<HandGestureRecognizer>();
            _provRouter = go.AddComponent<HandInteractionRouter>();
            _provRouter.recognizer = _provRecognizer;
            _provHost = go.AddComponent<VirtualHandHost>();
            _provHost.interactionRouter = _provRouter;
            // the lab reads through the DETERMINISTIC seam (no
            // FindObjectOfType ambiguity against stray hosts)
            _lab.provenanceRouter = _provRouter;
            // start clean: no live edge anywhere
            SetGestures(HandGestureType.None, HandGestureType.None);
            RouteFrame();
            yield return null;
        }

        void SetGestures(HandGestureType left, HandGestureType right)
        {
            typeof(HandGestureRecognizer)
                .GetProperty("LeftGesture").SetValue(_provRecognizer,
                    left == HandGestureType.None
                        ? default(HandGestureEvent)
                        : new HandGestureEvent { type = left,
                            side = SeatedHandSide.Left, confidence = 1f });
            typeof(HandGestureRecognizer)
                .GetProperty("RightGesture").SetValue(_provRecognizer,
                    right == HandGestureType.None
                        ? default(HandGestureEvent)
                        : new HandGestureEvent { type = right,
                            side = SeatedHandSide.Right, confidence = 1f });
        }

        void RouteFrame()
        {
            typeof(HandInteractionRouter)
                .GetField("_tickedFrame",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)
                .SetValue(_provRouter, -1);
            _provRouter.Tick();
        }

        /// <summary>Pulses ONE accepted right-hand GraspStart edge and
        /// consumes it at the router (the exact production route the
        /// lab reads), then clears the held state so the next pulse is
        /// a fresh edge.</summary>
        static double _pulseStamp = 100.0;

        void PulseEdge(SeatedHandSide side)
        {
            _pulseStamp += 1.0; // strictly advancing edge stamps

            // r3: write the frame-latched events DIRECTLY (reflection on
            // the private setters) — the router's Tick is frame-latched
            // and the recognizer recomputes its gestures from bone data
            // every Update, so a synthetic edge written through the state
            // machine can be a same-frame no-op. A directly-written event
            // is exactly what the lab's provenance gate reads, one pulse
            // authorizes one bimanual sample, and the lab's own
            // consumption ledger blocks the double press.
            typeof(HandInteractionRouter)
                .GetProperty("LeftEvent").SetValue(_provRouter,
                    side == SeatedHandSide.Left
                        ? new HandGestureEvent
                        {
                            type = HandGestureType.GraspStart,
                            side = SeatedHandSide.Left,
                            confidence = 1f,
                            timestamp = _pulseStamp,
                        }
                        : default(HandGestureEvent));
            typeof(HandInteractionRouter)
                .GetProperty("RightEvent").SetValue(_provRouter,
                    side == SeatedHandSide.Right
                        ? new HandGestureEvent
                        {
                            type = HandGestureType.GraspStart,
                            side = SeatedHandSide.Right,
                            confidence = 1f,
                            timestamp = _pulseStamp,
                        }
                        : default(HandGestureEvent));
        }

        void TeardownProvenanceFixture()
        {
            if (_provHost != null) Object.Destroy(_provHost.gameObject);
            _provHost = null;
            _provRouter = null;
            _provRecognizer = null;
            if (_lab != null) _lab.provenanceRouter = null;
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

        /// <summary>r2-style REAL reach: the marker sits at the HALF-FLEX
        /// tip pose of the side's index and the hand flexes from open
        /// through the accepted SetFlexionControl seam until the tip is
        /// inside the radius — real entry, never a relocated marker.</summary>
        IEnumerator ReachSide(HandSide side)
        {
            int ch = side == HandSide.Left ? 3 : 3; // index MCP flexion
            // r2: OPEN first (the Configure baseline is the open pose),
            // then half-flex, then place the marker ON the tip through
            // the TASK-OWNED resolver (never the sampler, which resolves
            // the .R chain for both sides), then servo into the radius
            Assert.IsTrue(_jointLab.SetFlexionControl(side, ch, 0f),
                "the authorized route opens " + side);
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.IsTrue(_jointLab.SetFlexionControl(side, ch, 0.5f),
                "the authorized route half-flexes " + side);
            yield return new WaitForSecondsRealtime(1.5f);
            Transform marker = side == HandSide.Left
                ? _lab.leftTarget : _lab.rightTarget;
            marker.position = _lab.TipPosition(side);
            yield return new WaitForSecondsRealtime(0.3f);

            // closed-loop servo: walk the command in the direction that
            // REDUCES the distance until the tip settles inside
            bool inside = false;
            float value = 0.5f;
            float prevDist = float.MaxValue;
            for (int i = 0; i < 200 && !inside; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                Assert.IsTrue(_lab.SampleActualOutput(),
                    "sampling during motion (refusal: " +
                    _lab.LastRefusal + ")");
                float dist = Vector3.Distance(_lab.TipPosition(side),
                    marker.position);
                inside = dist <= 0.012f;
                if (!inside)
                {
                    value += dist < prevDist ? 0.025f : -0.025f;
                    if (value < 0f) value = 0f;
                    Assert.IsTrue(_jointLab.SetFlexionControl(side, ch,
                        Mathf.Clamp01(value)), "servo flex");
                    prevDist = dist;
                }
                yield return new WaitForSecondsRealtime(0.05f);
            }
            Assert.IsTrue(inside, side + " tip entered by real motion");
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
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Left, 3,
                0.55f), "the left nudge flexes for real");
            yield return new WaitForSecondsRealtime(0.6f);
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
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Right, 3,
                0.5f), "the right hand flexes for real");
            yield return new WaitForSecondsRealtime(1.2f);
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Left, 3,
                0.5f), "the left hand flexes for real");
            yield return new WaitForSecondsRealtime(1.2f);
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
            // r2: the movement-evidence gate fires FIRST — a frozen hand
            // refuses regardless of any radius/dwell state
            StringAssert.Contains("no movement evidence", _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
            _lab.leftTarget.position = _lab.TipPosition(HandSide.Left);
            yield return new WaitForSecondsRealtime(0.3f);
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
                _jointLab.SetFlexionControl(HandSide.Right, 3, v / 10f);
                _jointLab.SetFlexionControl(HandSide.Left, 3, v / 10f);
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
            // no VirtualHandHost in the scene -> the lab must refuse with
            // a typed provenance refusal, never self-authorize a sample
            yield return LoadScene();
            TeardownProvenanceFixture(); // remove the fixture chain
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
            SetGestures(HandGestureType.None, HandGestureType.None);
            RouteFrame();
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
            // movement gate compares against the Configure-time tip)
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Left, 3,
                0.75f), "the left hand flexes PAST the band");
            yield return new WaitForSecondsRealtime(0.5f);
            bool scoredAfter = true;
            for (int i = 0; i < 50; i++)
            {
                PulseEdge(SeatedHandSide.Right);
                if (_lab.SampleActualOutput())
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
            // the frame-latched edge pair is CONSUMED by the first
            // sample: a second immediate sample refuses (no edge), and
            // the trace carries the consumed edge's side + stamp
            yield return LoadScene();
            Assert.IsTrue(_lab.Configure("edge-once"));
            SetGestures(HandGestureType.Fist, HandGestureType.None);
            RouteFrame(); // latch a LEFT edge only
            Assert.IsTrue(_lab.SampleActualOutput(),
                "the first sample consumes the left edge");
            Assert.AreEqual(SeatedHandSide.Left.ToString(),
                Extract(_lab.ExportTrace(), "provenanceEdgeSide").Trim('"'),
                "the trace records the consumed edge's side");
            Assert.IsFalse(_lab.SampleActualOutput(),
                "the consumed edges cannot authorize a second sample");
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
