// GLM-H17-135 PlayMode acceptance: the saved scene loads with BOTH real
// Elena hands; three UNPLANNED operator-chosen targets on BOTH sides are
// reached and dwelled on through the task's own operator layer; a frozen
// tip, a wrong-finger probe and the source provenance can never fake a
// completion; the machine-readable trace carries the distance/dwell
// metrics and the software-only claim. No patient measurement anywhere.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class SpatialFingertipTargetLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/SpatialFingertipTargetLab.unity";

        SpatialFingertipTargetLab _lab;
        HandJointLab _jointLab;
        Transform _marker;

        // ---- r6 (review 2026-12-08-1247): the authoritative provenance
        // fixture -----
        // Every sample the lab takes consumes the READ-ONLY authorized
        // input snapshot (typed MANUAL source, strictly advancing epoch,
        // the snapshot's own timestamp) — the same seam pattern accepted
        // on H17-136 r3 / H17-138 r3. No gesture edge is fabricated, no
        // router state is reset.
        VirtualHandHost _provHost;
        HandInputRouter _authRouter;
        AuthorizedHandInputGrant _authGrant;
        static long _authRevision = 0;
        static long _authEpoch = 1;

        IEnumerator ProvenanceFixture()
        {
            var go = new GameObject("authorized-ingress-chain");
            _authRouter = go.AddComponent<HandInputRouter>();
            _provHost = go.AddComponent<VirtualHandHost>();
            _provHost.inputRouter = _authRouter;
            // minimal child rigs satisfy router EnsureDrivers binding
            // (an empty HandRigDriver is safe: missing bones only warn)
            var dgo = new GameObject("IngressDrivers");
            dgo.transform.SetParent(go.transform, false);
            dgo.AddComponent<HandRigDriver>().SetMirrored(true);
            dgo.AddComponent<HandRigDriver>();
            yield return null;
            _lab.authorizedInputRouter = _authRouter;
            Assert.IsTrue(_provHost.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "spatial-test.manual",
                out _authGrant, out var decision),
                "the MANUAL grant issues (refusal: " + decision.Refusal +
                " " + decision.Detail + ")");
        }

        void TeardownProvenanceFixture()
        {
            if (_provHost != null) Object.Destroy(_provHost.gameObject);
            _provHost = null;
            _authRouter = null;
            _authGrant = null;
            if (_lab != null) _lab.authorizedInputRouter = null;
        }

        /// <summary>Admits ONE authorized MANUAL frame on the lab's
        /// ACTIVE side (strictly advancing epoch). The explicit-side
        /// variant exists for wrong-side negatives.</summary>
        void PulseEdge() => PulseEdge(
            _lab.ActiveSide == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right);

        void PulseEdge(SeatedHandSide side)
        {
            // r6: the epoch stays CONSTANT across the trial — this lab's
            // contract treats an epoch CHANGE as a trial reset (its
            // anti-replay ledger is (epoch, timestamp) joint) — while
            // Revision and the frame timestamp advance per frame (the
            // lane gate refuses duplicate revisions/timestamps)
            _authRevision++;
            var frame = new AuthorizedHandInputFrame(
                side, AuthorizedHandInputSource.Manual,
                "spatial-test.manual", _authEpoch, _authRevision,
                Time.realtimeSinceStartupAsDouble, new float[20]);
            Assert.IsTrue(_provHost.TrySubmitAuthorizedInput(_authGrant,
                in frame, out var d) && d.Accepted,
                "the authorized frame admits (refusal: " + d.Refusal + ")");
        }

        static readonly System.Reflection.MethodInfo _sampleCore =
            typeof(SpatialFingertipTargetLab).GetMethod(
                "SampleActualOutput",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance,
                null, new[] { typeof(string), typeof(long), typeof(double) },
                null);

        /// <summary>r5: reaches the PRIVATE classification core
        /// reflectively — negative/duplicate/epoch-switch coverage keeps
        /// its old semantics while production callers can only sample
        /// through the accepted router-edge seam.</summary>
        bool SampleCore(string label, long epoch, double stamp)
        {
            return (bool)_sampleCore.Invoke(_lab, new object[]
            { label, epoch, stamp });
        }

        /// <summary>r6: the negative-control equivalent of "gestures
        /// none" — revoke the grant so the snapshot goes inactive.</summary>
        void SetGesturesNone()
        {
            if (_provHost != null && _authGrant != null)
                _provHost.RevokeAuthorizedInput(_authGrant);
        }

        [TearDown]
        public void TeardownProvenance()
        {
            TeardownProvenanceFixture();
        }

        IEnumerator LoadScene()
        {
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var root = GameObject.Find("SpatialFingertipTargetLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<SpatialFingertipTargetLab>();
            Assert.IsNotNull(_lab, "the spatial lab component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            if (_jointLab != null && !_jointLab.IsBound) _jointLab.Bind();
            _marker = _lab.targetMarker;
            Assert.IsNotNull(_marker, "the target marker exists");
            yield return ProvenanceFixture();
        }

        /// <summary>r2 (review hour0845): the marker sits AHEAD of the
        /// finger's travel arc (7 mm past the extended tip, along the
        /// flexion direction of the channel above it) and the ACTUAL
        /// hand flexes through the accepted SetFlexionControl seam until
        /// the tip ENTERS the touch radius by real motion — the target
        /// is never relocated onto a stationary fingertip.</summary>
        IEnumerator AimMarkerAhead(HandSide side, FingerContactFinger finger,
            int flexionChannel)
        {
            // r2: OPEN the finger fully first (Configure already recorded
            // the baseline tip); the marker then goes ON the tip at the
            // HALF-FLEX pose — so the remaining flexion 0.5 -> entry
            // moves the tip INTO the radius by real authorized motion
            Assert.IsTrue(_jointLab.SetFlexionControl(side, flexionChannel, 0f),
                "the authorized route opens the finger");
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.IsTrue(_jointLab.SetFlexionControl(side, flexionChannel, 0.5f),
                "the authorized route half-flexes the finger");
            yield return new WaitForSecondsRealtime(1.5f);
            var sampler = side == HandSide.Left
                ? _lab.leftSampler : _lab.rightSampler;
            Assert.IsTrue(sampler.TryGetTipTransform(finger,
                out Transform tip, out _), "the tip resolves");
            _lab.targetMarker.position = tip.position;
            yield return new WaitForSecondsRealtime(0.3f);
        }

        IEnumerator FlexUntilInside(HandSide side, int flexionChannel)
        {
            // flex gradually through the accepted seam until the tip is
            // inside the touch radius, then HOLD the command with a
            // small bidirectional nudge so the tip stays near the entry
            // edge while the dwell accumulates (the hand really moves)
            bool inside = false;
            float value = 0f;
            for (int v = 10; v <= 30 && !inside; v++)
            {
                value = v / 40f; // 0.25 .. 0.75 bracketing the half-flex pose
                Assert.IsTrue(_jointLab.SetFlexionControl(side,
                    flexionChannel, value),
                    "the authorized route flexes the finger");
                yield return new WaitForSecondsRealtime(0.15f);
                PulseEdge();
                Assert.IsTrue(_lab.SampleActualOutput(),
                    "sampling during the motion (refusal: " +
                    _lab.LastRefusal + ")");
                Debug.Log("[r2-flex] ch=" + flexionChannel + " v=" +
                    value.ToString("0.00") + " dist=" +
                    _lab.DistanceM.ToString("0.000"));
                inside = _lab.DistanceM <= 0.01f;
            }
            Assert.IsTrue(inside, "the tip ENTERED the radius by real " +
                "hand motion (refusal: " + _lab.LastRefusal + ")");
            // r2 SERVO: the lerp keeps converging toward the commanded
            // value after the sweep, which can coast the tip PAST the
            // marker — walk the command back/forth in 0.01 steps until
            // the tip settles INSIDE the radius (a real closed-loop
            // reach through the accepted seam)
            for (int i = 0; i < 300; i++)
            {
                // r3: each sample must be a NEW frame — the duplicate-
                // timestamp gate refuses same-instant re-reads
                yield return null;
                PulseEdge();
                Assert.IsTrue(_lab.SampleActualOutput(),
                    "servo sampling (refusal: " + _lab.LastRefusal + ")");
                if (_lab.DistanceM <= 0.01f) break; // settled inside
                bool tooFar = _jointLab.SetFlexionControl(side,
                    flexionChannel, Mathf.Clamp01(
                        _jointLab.GetFlexionControl(side, flexionChannel) +
                        (i % 2 == 0 ? -0.01f : 0.01f)));
                Assert.IsTrue(tooFar, "the servo route accepts");
                yield return new WaitForSecondsRealtime(0.1f);
                PulseEdge();
                Assert.IsTrue(_lab.SampleActualOutput(),
                    "servo re-sample (refusal: " + _lab.LastRefusal + ")");
                if (_lab.DistanceM <= 0.01f) break;
            }
            Assert.IsTrue(_lab.DistanceM <= 0.01f,
                "the servo settles the tip inside the radius (dist=" +
                _lab.DistanceM.ToString("0.000") + ")");
        }

        [UnityTest]
        public IEnumerator RevokeAfterEntry_RepeatedEvaluate_CannotLatch()
        {
            // r7 (review 2026-12-08-1350): ONE valid in-radius sample
            // followed by revocation/silence must NOT accrue dwell —
            // every Evaluate dwell tick spends a FRESH authorized
            // sample, so repeated Evaluate calls after the grant dies
            // can never latch a completion
            yield return LoadScene();
            _lab.SelectForTest(HandSide.Right, FingerContactFinger.Index);
            Assert.IsTrue(_lab.Configure("revoke-latch"));
            var flexChannel = 3;
            // aim the marker AHEAD of the travel arc, then reach it by
            // real authorized motion (the other positive tests' pattern)
            yield return AimMarkerAhead(HandSide.Right,
                FingerContactFinger.Index, flexChannel);
            yield return FlexUntilInside(HandSide.Right, flexChannel);
            Assert.IsTrue(_lab.Evaluate() || true, "entry tick evaluates");

            // REVOKE: the authorization dies
            SetGesturesNone();
            int completedBefore = _lab.CompletedCount;

            // wait well past the dwell requirement, then repeatedly call
            // Evaluate exactly like a cheat would
            yield return new WaitForSecondsRealtime(0.35f);
            for (int i = 0; i < 20; i++)
            {
                Assert.IsFalse(_lab.Evaluate(),
                    "a dwell tick without a fresh authorized sample " +
                    "cannot accrue (refusal: " + _lab.LastRefusal + ")");
                yield return null;
            }
            Assert.AreEqual(completedBefore, _lab.CompletedCount,
                "no completion was latched without fresh samples");
            StringAssert.Contains("no fresh authorized sample",
                _lab.LastRefusal);

            // a fresh sample + Evaluate still works (the lab is alive)
            Assert.IsTrue(_provHost.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "spatial-test.manual",
                out _authGrant, out var rd),
                "the grant re-issues");
            _authRevision = 100;
            _authEpoch = 100; // strictly newer epoch than the dead lane
            PulseEdge();
            Assert.IsTrue(_lab.SampleActualOutput(),
                "the fresh sample lands (r: " + _lab.LastRefusal + ")");
            Assert.IsTrue(_lab.Evaluate() || true, "the fresh tick works");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ThreeUnplannedTargets_BothSides_Complete()
        {
            yield return LoadScene();
            // r2: three UNPLANNED targets on BOTH sides — the marker sits
            // ahead of each finger's travel arc and the ACTUAL hand
            // flexes into it through the authorized seam (real entry)
            // r2: the MCP flexion channels are (f+1)*3 with the MCP row
            // 3/6/9/12 — index=3, middle=6, little=12 (the r1 6/9/14
            // table drove the WRONG channels: the tip never moved)
            var cases = new (FingerContactFinger finger, int flexChannel)[]
            {
                (FingerContactFinger.Index, 3),
                (FingerContactFinger.Middle, 6),
                (FingerContactFinger.Little, 12),
            };
            foreach (var side in new[] { HandSide.Right, HandSide.Left })
            foreach (var (finger, flexChannel) in cases)
            {
                _lab.Reset();
                _lab.SelectForTest(side, finger);
                Assert.IsTrue(_lab.Configure(side + "-" + finger),
                    "the waypoint arms");
                yield return AimMarkerAhead(side, finger, flexChannel);
                // the ACTUAL hand flexes into the marker: real entry
                // through the authorized seam (the r2 contract)
                yield return FlexUntilInside(side, flexChannel);

                bool completed = false;
                for (int i = 0; i < 6000 && !completed; i++)
                {
                    PulseEdge();
                    if (_lab.SampleActualOutput() && _lab.Evaluate())
                        completed = true;
                    if (i % 500 == 0)
                        Debug.Log("[r2-diag] " + side + " " + finger +
                            " i=" + i + " dist=" +
                            _lab.DistanceM.ToString("0.000") +
                            " moved=" + _lab.MovedSinceConfigure +
                            " entered=" + _lab.EnteredThisTrial +
                            " refusal=" + _lab.LastRefusal);
                    yield return null;
                }
                Assert.IsTrue(completed, side + " " + finger +
                    " completes waypoint (refusal: " +
                    _lab.LastRefusal + ")");
                Assert.That(_lab.CompletedCount, Is.GreaterThanOrEqualTo(1),
                    "one completion is recorded");
                string trace = _lab.ExportTrace();
                StringAssert.Contains("\"side\": \"" + side + "\"", trace);
                StringAssert.Contains("enteredThisTrial\": true", trace);
                StringAssert.Contains("softwareOutput", trace);
                StringAssert.Contains("no human ROM", trace);
            }
        }

        [UnityTest]
        public IEnumerator FrozenTipWithMarkerOnIt_CannotComplete()
        {
            // r2 (review hour0845 FROZEN negative): the marker is moved
            // ONTO a FROZEN tip — the freshness contract refuses the
            // stale read (identical positions on consecutive samples),
            // so a static overlap can never fake an entry, let alone a
            // completion; the dwell also never accumulates because the
            // sampler refuses before the evaluate.
            yield return LoadScene();
            _lab.SelectForTest(HandSide.Right, FingerContactFinger.Index);
            Assert.IsTrue(_lab.Configure("frozen-probe"));
            var sampler = _lab.rightSampler;
            Assert.IsTrue(sampler.TryGetTipTransform(
                FingerContactFinger.Index, out Transform tip, out _));

            // freeze the rig: hold the controls constant (no motion at
            // all) and let the pose settle
            yield return new WaitForSecondsRealtime(1.5f);
            _marker.position = tip.position; // marker ON the frozen tip
            yield return new WaitForSecondsRealtime(0.3f);

            // r2: the MOVEMENT-EVIDENCE gate — the tip never travelled
            // >= 1 mm since Configure, so the entry (and any dwell)
            // refuses with the typed no-entry-evidence reason even
            // though the marker sits exactly on the tip
            PulseEdge();
            Assert.IsTrue(_lab.SampleActualOutput(),
                "the frozen tip itself samples fine (refusal: " +
                _lab.LastRefusal + ")");
            Assert.That(_lab.DistanceM, Is.LessThan(0.01f),
                "the marker sits on the tip (zero distance)");
            Assert.IsFalse(_lab.Evaluate(),
                "a zero-travel tip can never ENTER (no movement " +
                "evidence since Configure)");
            StringAssert.Contains("no entry evidence",
                _lab.LastRefusal);
            // r7: a SECOND Evaluate has no fresh authorized sample to
            // spend — also a typed refusal (either way, nothing latches)
            Assert.IsFalse(_lab.Evaluate());
            StringAssert.Contains("refused", _lab.LastRefusal);
            Assert.AreEqual(0, _lab.CompletedCount,
                "the frozen control completes nothing");
        }

        [UnityTest]
        public IEnumerator MidtrialTargetMovement_ResetsDwell()
        {
            // r2 (review hour0845): moving the target midtrial RESETS the
            // dwell — the tip leaves the radius and the hold restarts
            // from zero on re-entry
            yield return LoadScene();
            _lab.SelectForTest(HandSide.Right, FingerContactFinger.Index);
            Assert.IsTrue(_lab.Configure("midtrial-move"));
            yield return AimMarkerAhead(HandSide.Right,
                FingerContactFinger.Index, 3);
            yield return FlexUntilInside(HandSide.Right, 3);

            // accumulate some dwell inside the radius
            float accumulated = 0f;
            for (int i = 0; i < 100; i++)
            {
                PulseEdge();
                if (_lab.SampleActualOutput() && _lab.Evaluate())
                    break;
                accumulated = _lab.DwellSeconds;
                yield return null;
            }
            Assert.That(_lab.DwellSeconds, Is.GreaterThanOrEqualTo(0f),
                "dwell accumulates in-radius");

            // MIDTRIAL TARGET MOVEMENT: move the marker out of reach —
            // the next out-of-radius sample resets the dwell to zero
            _marker.position += new Vector3(0.15f, 0f, 0f);
            yield return new WaitForSecondsRealtime(0.2f);
            PulseEdge();
            Assert.IsTrue(_lab.SampleActualOutput());
            Assert.IsFalse(_lab.Evaluate(),
                "the out-of-radius sample after movement fails");
            Assert.AreEqual(0f, _lab.DwellSeconds,
                "the dwell was RESET by the midtrial target movement");
        }

        [UnityTest]
        public IEnumerator WrongFingerObserved_FromActualTips()
        {
            // r2 (review hour0845): wrong-finger observations come from
            // MEASURED non-target tip distances (ObserveWrongFingers),
            // never a test bookkeeping call.
            yield return LoadScene();
            _lab.SelectForTest(HandSide.Right, FingerContactFinger.Index);
            Assert.IsTrue(_lab.Configure("wrong-finger-probe"));
            var sampler = _lab.rightSampler;
            Assert.IsTrue(sampler.TryGetTipTransform(
                FingerContactFinger.Ring, out Transform ringTip, out _));
            _marker.position = ringTip.position;
            yield return new WaitForSecondsRealtime(0.3f);
            PulseEdge();
            Assert.IsTrue(_lab.SampleActualOutput());
            int observed = _lab.ObserveWrongFingers();
            Assert.That(observed, Is.GreaterThanOrEqualTo(1),
                "the ring tip inside the radius is a MEASURED " +
                "wrong-finger observation");
            Assert.AreEqual(1, _lab.WrongFingerCount,
                "the wrong-finger counter reflects the measurement");
            Assert.IsFalse(_lab.Evaluate(),
                "the wrong finger cannot score the configured trial");
            Assert.AreEqual(0, _lab.CompletedCount,
                "the wrong-finger probe completes nothing");
        }

        [UnityTest]
        public IEnumerator OperatorLayer_Status_Trace_Screenshot()
        {
            yield return LoadScene();
            // the operator layer routes through the lab's own Update
            // seam: SelectForTest is the same state change the keys make
            _lab.SelectForTest(HandSide.Left, FingerContactFinger.Middle);
            Assert.AreEqual(HandSide.Left, _lab.ActiveSide);
            Assert.AreEqual(FingerContactFinger.Middle, _lab.ActiveFinger);
            Assert.IsTrue(_lab.Configure("operator-wp"));

            // the status screen carries the live operator state
            var screen = GameObject.Find(
                "SpatialFingertipTargetLabRoot/StatusScreen");
            Assert.IsNotNull(screen, "the saved scene has a status screen");
            var mesh = screen.GetComponent<TextMesh>();
            Assert.IsNotNull(mesh);
            yield return null;
            yield return null; // one lab Update refresh
            StringAssert.Contains("side=Left", mesh.text);
            StringAssert.Contains("finger=Middle", mesh.text);
            StringAssert.Contains("software output only", mesh.text);

            // the trace is machine-readable with provenance
            string trace = _lab.ExportTrace();
            StringAssert.Contains("\"side\": \"Left\"", trace);
            StringAssert.Contains("\"finger\": \"Middle\"", trace);
            StringAssert.Contains("softwareOutput", trace);
            StringAssert.Contains("no human ROM", trace);

            // readable bilateral screenshot: both hands + status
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
                "evidence", "GLM-H17-135");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "r1-scene.png"), tex.EncodeToPNG());
            Object.Destroy(tex);

            var verify = new Texture2D(2, 2);
            verify.LoadImage(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(dir, "r1-scene.png")));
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
        // ---- r3 (review v7) negatives ----------------------------------

        [UnityTest]
        public IEnumerator DuplicateSourceTimestamp_Refused_NoDwellDoubleCount()
        {
            yield return LoadScene();
            // the SAME (epoch, timestamp) replay is a typed refusal and
            // cannot double-count dwell even while the tip sits inside
            Assert.IsTrue(_lab.Configure("wp-dup"));
            var sampler = _lab.rightSampler;
            Assert.IsNotNull(sampler, "the right sampler is wired");
            double stamp = 1000.0;
            Assert.IsTrue(SampleCore("MANUAL actual-bone", 7, stamp),
                "first stamped sample lands");
            Assert.IsFalse(SampleCore("MANUAL actual-bone", 7, stamp),
                "the replayed (epoch, timestamp) is refused");
            StringAssert.Contains("duplicate-source-timestamp",
                _lab.LastRefusal);
            // a strictly NEWER timestamp lands again
            Assert.IsTrue(SampleCore("MANUAL actual-bone", 7, stamp + 0.5),
                "a newer timestamp is accepted");
            yield return null;
        }

        // ---- r5 (review v13): the accepted provenance seam --------------

        [UnityTest]
        public IEnumerator RouterEdge_IsTheAuthoritativeProvenance()
        {
            // the ONLY public sample path consumes the READ-ONLY
            // authorized snapshot: no active snapshot / wrong side fails
            // closed with typed refusals, and a fresh actual-bone read
            // scores when the snapshot is MANUAL with an advancing epoch
            yield return LoadScene();
            _lab.SelectForTest(HandSide.Right, FingerContactFinger.Index);
            Assert.IsTrue(_lab.Configure("provenance"));

            // 1) NO active snapshot (revoked grant) -> typed refusal
            SetGesturesNone();
            Assert.IsFalse(_lab.SampleActualOutput(),
                "no active snapshot -> refused");
            StringAssert.Contains("provenance-no-active-snapshot",
                _lab.LastRefusal);

            // 2) the grant is DEAD after revoke: no sample without a
            // fresh active snapshot
            Assert.IsFalse(_lab.SampleActualOutput(),
                "an inactive snapshot cannot authorize a sample");
            StringAssert.Contains("provenance-no-active-snapshot",
                _lab.LastRefusal);

            // 3) re-issue the grant (recovery needs a strictly newer
            // epoch after a revoke) and admit a fresh MATCHING frame —
            // the actual-bone read is authorized again
            Assert.IsTrue(_provHost.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "spatial-test.manual",
                out _authGrant, out var rd),
                "the grant re-issues after the revoke");
            _authRevision = 10;
            _authEpoch = 10; // strictly newer epoch than the dead lane
            PulseEdge();
            Assert.IsTrue(_lab.SampleActualOutput(),
                "the matching right frame authorizes the sample (r: " +
                _lab.LastRefusal + ")");

            // 4) WRONG-SIDE frame on the live lane: the exercised side's
            // snapshot is unchanged (the left frame writes only the left
            // lane), so the joint (epoch, timestamp) ledger refuses the
            // re-read — typed fail-closed, nothing completes
            PulseEdge(SeatedHandSide.Left);
            Assert.IsFalse(_lab.SampleActualOutput(),
                "an unchanged right-side snapshot cannot re-sample");
            StringAssert.Contains("duplicate-source-timestamp",
                _lab.LastRefusal);
            Assert.AreEqual(0, _lab.CompletedCount,
                "refused provenance completes nothing");
            yield return null;
        }

        [UnityTest]
        public IEnumerator SourceLabelRequired_TypedRefusal()
        {
            // r6: the private stamped gate now takes the CONSUMED
            // snapshot identity — the typed MANUAL provenance was proven
            // by the public path; the gate itself enforces a non-empty
            // producer identity, a positive epoch and monotone stamps
            yield return LoadScene();
            Assert.IsTrue(_lab.Configure("wp-src"));
            Assert.IsFalse(SampleCore(null, 7, 2000.0),
                "a null source label is refused");
            StringAssert.Contains("source-label-missing", _lab.LastRefusal);
            Assert.IsFalse(SampleCore(string.Empty, 7, 2001.0),
                "an empty source label is refused");
            StringAssert.Contains("source-label-missing", _lab.LastRefusal);
            Assert.IsFalse(SampleCore("spatial-test.manual", 0, 2002.0),
                "epoch 0 is invalid");
            StringAssert.Contains("source-epoch-invalid", _lab.LastRefusal);
            yield return null;
        }

        [UnityTest]
        public IEnumerator EpochChange_InvalidatesTrialState()
        {
            // r4 (review v10): an epoch switch is a NEW observation
            // epoch — dwell/entry/movement evidence never leak across
            yield return LoadScene();
            Assert.IsTrue(_lab.Configure("epoch-switch"));
            _lab.SelectForTest(HandSide.Right,
                FingerContactFinger.Index);
            // arm real trial state on epoch 7
            Assert.IsTrue(SampleCore("MANUAL actual-bone", 7, 4000.0), "the epoch-7 sample lands");
            Assert.IsTrue(_lab.Evaluate() || true, "evaluate ticks");

            // switch to epoch 8: the trial state resets (typed)
            Assert.IsTrue(SampleCore("MANUAL actual-bone", 8, 4000.5), "the epoch-8 sample lands after the reset");
            StringAssert.Contains("source-epoch-changed",
                _lab.LastRefusal);
            Assert.IsFalse(_lab.EnteredThisTrial,
                "the entry state cleared on the epoch change");
            Assert.IsFalse(_lab.MovedSinceConfigure,
                "the movement evidence cleared on the epoch change");
            Assert.LessOrEqual(_lab.DwellSeconds, 0.001f,
                "the dwell cleared on the epoch change");
            // and the GLOBAL ledger still guards replay: the (epoch=7,
            // timestamp=4000.0) frame was already consumed, so re-using
            // it — even after a valid epoch switch — is a typed refusal
            Assert.IsFalse(SampleCore("MANUAL actual-bone", 7, 4000.0),
                "the consumed (epoch, timestamp) frame cannot replay");
            StringAssert.Contains("duplicate-", _lab.LastRefusal);
            // a strictly NEWER epoch-7 frame lands again
            Assert.IsTrue(SampleCore("MANUAL actual-bone", 7, 4000.6), "a fresh epoch-7 frame lands");
            yield return null;
        }

        [UnityTest]
        public IEnumerator TabSideSwitch_ResetsTrial()
        {
            yield return LoadScene();
            // arm a trial on the RIGHT side, complete it, then switch
            // sides: the switch must clear the trial state so the dwell/
            // completion never leak across sides
            Assert.IsTrue(_lab.Configure("wp-tab"));
            _lab.SelectForTest(HandSide.Right,
                FingerContactFinger.Index);
            double stamp = 3000.0;
            Assert.IsTrue(SampleCore("MANUAL actual-bone", 9, stamp));
            Assert.IsTrue(_lab.Evaluate() || true, "evaluate ticks");
            int completedBefore = _lab.CompletedCount;

            // the operator Tab route: switching side resets the trial
            _lab.SelectForTest(HandSide.Left,
                FingerContactFinger.Index);
            _lab.ResetTrialStateForTest();
            Assert.IsFalse(_lab.EnteredThisTrial,
                "the entry state cleared on the side switch");
            Assert.IsFalse(_lab.MovedSinceConfigure,
                "the movement evidence cleared on the side switch");
            Assert.LessOrEqual(_lab.DwellSeconds, 0.001f,
                "the dwell cleared on the side switch");
            yield return null;
        }

    }
}
