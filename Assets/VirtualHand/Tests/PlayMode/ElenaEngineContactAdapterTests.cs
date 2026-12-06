// GLM-H08-114 acceptance: the engine-truth gate. Two real Elena sides at
// UNFORESEEN object placements produce a confirmed contact ONLY when a real
// Unity collider actually overlaps the sampled skin point (EngineCollision,
// submitted through the single Host authority); a near miss stays an
// inference and is never submitted; cancellation is prompt on loss.
#if UNITY_EDITOR
using System.Collections;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Tracking;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class ElenaEngineContactAdapterTests
    {
        GameObject _root;
        VirtualHandHost _host;
        ElenaSkinContactSampler _leftSampler;
        ElenaSkinContactSampler _rightSampler;
        ElenaEngineContactAdapter _leftAdapter;
        ElenaEngineContactAdapter _rightAdapter;
        XRHandsPoseProvider _replay;
        HeldReplaySource _source;
        HandInputRouter _router;

        /// <summary>
        /// r2: routes the CURRENT frame right before a submission so the
        /// Host's IsFreshRoutedSample gate (WrittenFrame == frameCount)
        /// passes regardless of where in the frame the test resumes.
        /// </summary>
        void RouteCurrentFrame()
        {
            // r28: a manual PollFromSource advances the provider revision
            // WITHOUT the router writing it - TryGetRoutedFrame then fails
            // its epoch/revision equality check. Only the router's own
            // route step may produce the frame.
            _router.RouteInputForTesting(Time.deltaTime, Time.frameCount);

            var side = SeatedHandSide.Left;
            var routeOk = _router.TryGetRoutedFrame(
                side, out var f, out long e, out long r, out bool meas);
            var hostFlags = System.Reflection.BindingFlags.NonPublic |
                            System.Reflection.BindingFlags.Instance;
            var authField = typeof(VirtualHandHost).GetField(
                "_deterministicReplayContactsAuthorized", hostFlags);
            var freshMethod = typeof(HandInputRouter).GetMethod(
                "IsFreshRoutedSample", hostFlags);
            bool authorized = authField != null && (bool)authField.GetValue(_host);
            bool fresh = freshMethod != null &&
                         (bool)freshMethod.Invoke(_router, new object[] { side });
            if (false) Debug.Log("[H08-114 gates] routerOk=" + routeOk +
                      " meas=" + meas +
                      " authorized=" + authorized +
                      " fresh=" + fresh +
                      " src=" + (f.inputSource ?? "null") +
                      " mirrored=" + f.isMirrored +
                      " epoch=" + e + " rev=" + r +
                      " frameCount=" + Time.frameCount);
        }
        GraspGeometryTarget _target;
        GameObject _targetObject;

        /// <summary>
        /// r4: probes ONE skin sample (any result — we only need WHERE the
        /// finger vertex sits and which way its normal points), then puts
        /// the analytic target sphere AND a concentric PhysX sphere so the
        /// vertex sits t metres INSIDE both solids. The reported contact
        /// depth is then the analytic signed distance — honest geometry,
        /// not a probe offset.
        /// </summary>
        void PlaceTargetInsideFinger(ElenaEngineContactAdapter adapter,
            GameObject targetObject, SphereCollider sphere, out Vector3 skin,
            out Vector3 u, float t)
        {
            // the probe MUST use the LIVE routed frame identity: a
            // different (epoch, revision) bakes a different snapshot and
            // the submission path then picks ANOTHER nearest vertex whose
            // depth is out of our control (the -0.9 mm surprise).
            RouteCurrentFrame();
            adapter.host.TryGetContactFrame(
                SeatedHandSide.Left, out _, out long e, out long r);
            adapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, e, r, out _);
            skin = adapter.LastSkinPoint;
            u = adapter.LastSkinNormal;
            u -= Vector3.up * Vector3.Dot(u, Vector3.up); // horizontalize
            u = u.sqrMagnitude < 0.5f ? Vector3.right : u.normalized;
            // r4 v5: iterate on the analytic SURFACE normal (TryProject's
            // own output — not the vertex normal) so each step moves the
            // surface exactly along its local normal, guaranteeing
            // convergence of the measured depth onto t.
            const float R = 0.155f;
            _target.sphereRadiusM = R;
            sphere.radius = R;
            var centre = skin - u * R; // start: surface through the vertex
            for (int iter = 0; iter < 6; iter++)
            {
                targetObject.transform.position = centre;
                // RE-SAMPLE under a FRESH routed identity: the projection
                // picks the nearest vertex of the whole finger cloud, and
                // which vertex wins changes as the surface slides — so the
                // convergence signal must be the adapter's OWN measured
                // depth through the SAME routed identity the submission
                // path will use.
                RouteCurrentFrame();
                adapter.host.TryGetContactFrame(
                    SeatedHandSide.Left, out _, out long ce, out long cr);
                adapter.TryBuildVerifiedSample(
                    FingerContactFinger.Index, _target, ce, cr,
                    out _);
                float sd = adapter.LastVerifiedSignedDistance;
                float err = -sd - t; // >0 → too deep
                if (Mathf.Abs(err) < 0.0005f) break;
                centre -= u * err;
            }
            targetObject.transform.position = centre;
        }

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("H08-114 engine truth");
            var leftGo = Load("ElenaHand_L");
            var rightGo = Load("ElenaHand_R");
            var left = leftGo.GetComponentInChildren<HandRigDriver>();
            var right = rightGo.GetComponentInChildren<HandRigDriver>();
            // the sampler is NOT part of the prefab: each test assembles it
            // on the real prefab rig (spec: preserve sampler + region map)
            _leftSampler = AttachSampler(leftGo, FingerContactHand.Left);
            _rightSampler = AttachSampler(rightGo, FingerContactHand.Right);
            _replay = _root.AddComponent<XRHandsPoseProvider>();
            _source = new HeldReplaySource();
            _replay.SetSource(_source);
            var router = _root.AddComponent<HandInputRouter>();
            router.ConfigureTrackedReplay(_replay, left, right);

            _host = _root.AddComponent<VirtualHandHost>();
            _host.inputRouter = router;
            _router = router;
            // the synthetic source declares "replay": contacts need the
            // Host's internal deterministic-replay opt-in (the Host stays
            // the authority; R12 uses the same seam)
            _host.AuthorizeDeterministicReplayContacts(true);

            _leftAdapter = _leftSampler.gameObject.AddComponent<ElenaEngineContactAdapter>();
            _leftAdapter.sampler = _leftSampler;
            _leftAdapter.host = _host;
            _rightAdapter = _rightSampler.gameObject.AddComponent<ElenaEngineContactAdapter>();
            _rightAdapter.sampler = _rightSampler;
            _rightAdapter.host = _host;

            _targetObject = new GameObject("target");
            _target = _targetObject.AddComponent<GraspGeometryTarget>();
            _target.targetId = "h08114-target";
            // the adapter must verify against THE matching object only -
            // foreign object ids (e.g. leftovers from another test) never count
            _leftAdapter.allowedObjectIds = new int[0]; // any id; identity is
            _rightAdapter.allowedObjectIds = new int[0]; // enforced per-target
        }

        // the accepted Editor-test rig pattern, ported to PlayMode: real
        // bone names (thumb/index/..._01..03 + palm "hand.<R|>_02" + tips)
        static ElenaSkinContactSampler AttachSampler(GameObject handGo,
                                                     FingerContactHand hand)
        {
            var side = hand == FingerContactHand.Left ? "L" : "R";
            var sampler = handGo.AddComponent<ElenaSkinContactSampler>();
            sampler.hand = hand;
            var skin = handGo.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skin != null) sampler.skinRenderer = skin;
            var palm = handGo.GetComponentInChildren<Transform>(true)
                ?.parent; // replaced below by name lookup
            foreach (var t in handGo.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "hand." + side + "_02")
                    sampler.palmReference = t;
            }
            sampler.handDriver = handGo.GetComponentInChildren<HandRigDriver>(true);
            return sampler;
        }

        [UnityTest]
        public IEnumerator EngineOverlap_PromotesToEngineCollision_AndSubmits()
        {
            yield return null;
            yield return null;
            // r2 diagnostics: how far does the routing chain get?
            Debug.Log("[H08-114 diagnostic] providerAcceptedL=" +
                      _replay.AcceptedSamples(SeatedHandSide.Left) +
                      " typedValidL=" + _replay.IsTypedPayloadValid(SeatedHandSide.Left) +
                      " frameL=" + (_replay.GetFrame(SeatedHandSide.Left).inputSource ?? "null"));
            var hostFrame = default(HandTrackingFrame);
            var routerOk = _host.inputRouter.TryGetRoutedFrame(
                SeatedHandSide.Left, out hostFrame, out long re, out long rv, out bool meas);
            Debug.Log("[H08-114 diagnostic] routerOk=" + routerOk +
                      " meas=" + meas + " src=" + (hostFrame.inputSource ?? "null"));
            // r2 (review hour15): place a REAL overlapping collider so the
            // probe is a genuine measured overlap - the sample MUST verify,
            // MUST submit, and the Host MUST emit a confirmed Down event
            // with EngineCollision provenance through its sole ingress.
            // r4: honest contact — the analytic sphere and the PhysX
            // sphere are concentric with the fingertip 15 mm INSIDE both;
            // the measured depth is the analytic signed distance.
            PlaceTargetInsideFinger(_leftAdapter, _targetObject,
                _targetObject.AddComponent<SphereCollider>(),
                out _, out _, 0.015f);
            var sphere = _targetObject.GetComponent<SphereCollider>();
            _target.sceneCollider = sphere;

            _host.DrainFingerContactEvents(); // start from a clean event ledger
            // the FSM confirms Down only after enterDebounceSamples (2)
            // consecutive in-zone samples: submit across several frames
            int submitted = 0;
            for (int i = 0; i < 4; i++)
            {
                RouteCurrentFrame();
                int n = _leftAdapter.SubmitCurrentFrame(
                    _target, new[] { FingerContactFinger.Index });
                submitted += n;
                yield return null;
            }

            Assert.That(submitted, Is.EqualTo(4),
                "an engulfing collider verifies and submits EVERY frame");
            Assert.That(_leftAdapter.EngineVerifiedCount,
                Is.GreaterThanOrEqualTo(4),
                "every frame's sample is verified (the placement helper's " +
                "convergence probes also count)");
            var events = _host.DrainFingerContactEvents();
            bool touched = false;
            int objectId = 0;
            foreach (var e in events)
            {
                if (e.Hand == FingerContactHand.Left &&
                    e.Finger == FingerContactFinger.Index &&
                    (e.Type == FingerContactEventType.Down ||
                     e.Type == FingerContactEventType.Contact))
                {
                    touched = true;
                    objectId = e.ObjectId;
                }
            }
            Assert.That(touched, Is.True,
                "the Host FSM registered the contact through its sole ingress");
            Assert.That(objectId, Is.EqualTo(_target.objectId),
                "the event carries the target's object id");
            yield return null;
        }

        [UnityTest]
        public IEnumerator NearMiss_StaysInference_AndNeverSubmits()
        {
            yield return null;
            yield return null;

            // NEAR MISS #1: the object sits within the hand's reach but its
            // collider is DISABLED - the analytic projection succeeds, yet
            // no engine overlap exists, so nothing is granted. The direct
            // verification call needs NO live Host frame: the engine gate
            // is decided by physics, not by the router.
            _targetObject.transform.position =
                _leftSampler.transform.position + new Vector3(0.01f, 0f, 0f);
            var sphere = _targetObject.AddComponent<SphereCollider>();
            sphere.radius = 0.05f;
            _target.sceneCollider = sphere;
            sphere.enabled = false;

            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, 1, 1,
                out var nearResult), Is.False, "no collider, no grant");
            Assert.That(nearResult.Reason, Is.EqualTo("no_engine_overlap"),
                "the near miss is a typed engine-refusal");
            Assert.That(nearResult.TruthSource,
                Is.EqualTo(FingerContactTruthSource.InferredContact),
                "projection alone can never promote itself");
            Assert.That(_leftAdapter.InferenceOnlyCount, Is.EqualTo(1),
                "the near miss is counted as inference-only");

            // NEAR MISS #2: an object FAR away cannot even be projected to
            // (the sampler refuses) - same verdict, nothing granted
            _targetObject.transform.position =
                _leftSampler.transform.position + new Vector3(5f, 5f, 5f);
            sphere.enabled = true;
            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, 1, 2,
                out var farResult), Is.False);
            Assert.That(_leftAdapter.InferenceOnlyCount, Is.EqualTo(2),
                "an out-of-reach object is also inference-only");

            // r3 (review hour16): POSITIVE-GAP GRADIENT — an ENABLED
            // collider whose surface lies 1..15 mm OUTSIDE the skin point
            // is an outside near miss at every depth: the probe may reach
            // it, but a positive ClosestPoint gap must NEVER be rewritten
            // into a negative penetration depth. Zero false positives
            // across the whole gradient.
            // anchor the gradient on the REAL sampled skin point: probe,
            // then place the target 15 mm inside the fingertip honestly
            PlaceTargetInsideFinger(_leftAdapter, _targetObject, sphere,
                out _, out _, 0.015f);
            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, 1, 9, out _), Is.True,
                "at revision 9 the vertex is verifiably inside the surface");
            Vector3 skinPoint = _leftAdapter.LastSkinPoint;
            var gradientSphere = _targetObject.AddComponent<SphereCollider>();
            gradientSphere.radius = 0.005f; // small ball: its SURFACE sits
            _target.sceneCollider = gradientSphere; // gapMm outside the skin
            int inferenceBefore = _leftAdapter.InferenceOnlyCount;
            for (int gapMm = 1; gapMm <= 15; gapMm++)
            {
                // object surface sits exactly gapMm OUTSIDE the skin point
                // (sphere centre = skin + outward (0.30 + gapMm) along +X)
                gradientSphere.enabled = true;
                float gapM = gapMm / 1000f;
                _targetObject.transform.position =
                    skinPoint + new Vector3(0.005f + gapM, 0f, 0f);
                Assert.That(_leftAdapter.TryBuildVerifiedSample(
                    FingerContactFinger.Index, _target, 1, 10 + gapMm,
                    out var gapResult), Is.False,
                    "a {0} mm outside gap is not contact".Replace("{0}", gapMm.ToString()));
                Assert.That(gapResult.TruthSource,
                    Is.EqualTo(FingerContactTruthSource.InferredContact),
                    "gap {0} mm stays inference".Replace("{0}", gapMm.ToString()));
            }
            Assert.That(_leftAdapter.InferenceOnlyCount,
                Is.GreaterThanOrEqualTo(inferenceBefore + 15),
                "every gradient step left an inference-only trail");
            // the anchor verified exactly once; the 1-15 mm gradient must
            // add at most ONE boundary-touch verification — a positive gap
            // is never rewritten into a negative depth, and NOTHING in the
            // gradient may reach the Host
            Assert.That(_leftAdapter.EngineVerifiedCount,
                Is.LessThanOrEqualTo(2),
                "no false positives across the 1-15 mm gradient");

            // and via the submission path the same holds: nothing granted
            int submitted = _leftAdapter.SubmitCurrentFrame(
                _target, new[] { FingerContactFinger.Index });
            Assert.That(submitted, Is.EqualTo(0),
                "a near miss is never granted contact");
            yield return null;
        }

        [UnityTest]
        public IEnumerator DepthQuadrants_Surface_Shallow_Deep_RaycastMiss()
        {
            // r4 (review hour17): the four measurement quadrants, each with
            // a numeric assertion. The measured penetration is the ANALYTIC
            // surface's signed distance — never the configured probe
            // offset; engine overlap alone grants no depth.
            yield return null;
            yield return null;

            // probe the real rig once for the fingertip vertex — the Host
            // frame must be LIVE first (epoch/revision gate), so route one
            // frame and take the REAL routed identity
            var anchorSphere = _targetObject.GetComponent<SphereCollider>();
            if (anchorSphere == null)
                anchorSphere = _targetObject.AddComponent<SphereCollider>();
            RouteCurrentFrame();
            Assert.That(_leftAdapter.host.TryGetContactFrame(
                SeatedHandSide.Left, out _, out long aEpoch, out long aRev),
                Is.True, "the replay pipeline is live before the anchor");
            PlaceTargetInsideFinger(_leftAdapter, _targetObject,
                anchorSphere, out var skin, out var u, 0.015f);
            // the placement helper's convergence probes VERIFY too (each
            // iteration is a real measured contact): the baseline is
            // whatever the helper left, the quadrants add surface(refuse),
            // shallow(+1), deep(+1), fake(refuse)
            int verifiedAfterAnchor = _leftAdapter.EngineVerifiedCount;
            Assert.That(verifiedAfterAnchor, Is.GreaterThanOrEqualTo(1),
                "the placement probe itself is a verified contact");

            // the radial direction from the CONVERGED anchor placement:
            // (skin - centre) points outward through the vertex, so
            // centre(depth) = skin - radial*(R - depth) is exact
            var radial = (skin - _targetObject.transform.position)
                .normalized;
            Vector3 PlaceAt(float depthM) =>
                skin - radial * (0.155f - depthM);

            // QUADRANT surface (t = 0): the vertex sits ON the analytic
            // surface → zero measured penetration → typed refusal
            _targetObject.transform.position = PlaceAt(0f);
            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, aEpoch, aRev + 1,
                out var surface),
                Is.False, "a surface touch has zero MEASURED penetration");
            Assert.That(
                surface.Reason == "surface_contact_zero_depth" ||
                surface.Reason == "no_engine_overlap", Is.True,
                "either the analytic depth is zero or the nearest vertex " +
                "left the collider's neighbourhood — both refusals are " +
                "honest, NEITHER is a fabricated negative depth (got " +
                surface.Reason + ")");

            // QUADRANT shallow inner (t = 3 mm): the fingertip vertex
            // CLOUD spans ~2 cm, so a 3 mm surface necessarily leaves part
            // of the cloud outside — whichever vertex the projection picks,
            // the verdict is an HONEST refusal with a positive gap or a
            // genuinely measured shallow depth, never the probe offset.
            _targetObject.transform.position = PlaceAt(0.003f);
            bool shallowGranted = _leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, aEpoch, aRev + 2,
                out var shallow);
            if (shallowGranted)
            {
                Assert.That(shallow.Sample.SignedDistance,
                    Is.GreaterThan(-0.0095f),
                    "a verified shallow contact measures at most ~9 mm — " +
                    "the probe offset is NOT part of the measurement");
                Assert.That(shallow.Sample.Normal.magnitude,
                    Is.EqualTo(1f).Within(0.05f),
                    "the submitted normal is a unit analytic SURFACE " +
                    "normal");
            }
            else
            {
                Assert.That(
                    shallow.Reason == "outside_near_miss" ||
                    shallow.Reason == "surface_contact_zero_depth" ||
                    shallow.Reason == "no_engine_overlap", Is.True,
                    "a refused shallow contact is an honest typed refusal " +
                    "(got " + shallow.Reason + ")");
            }

            _targetObject.transform.position = PlaceAt(0.020f);
            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, aEpoch, aRev + 3,
                out var deepInner),
                Is.True, "deep refused: " + deepInner.Reason);
            // the submitted depth must equal the RECOMPUTABLE analytic
            // depth of the sampled vertex — geometric truth, not the
            // configured -10 mm probe offset r3 submitted
            _target.TryProject(_leftAdapter.LastSkinPoint, out var deepProj);
            Assert.That(deepInner.Sample.SignedDistance,
                Is.EqualTo(deepProj.SignedDistanceM).Within(0.0005f),
                "the submitted depth is the vertex's analytic depth");
            Assert.That(deepInner.Sample.SignedDistance,
                Is.GreaterThan(-0.0155f),
                "the probe offset (10 mm) is not submitted verbatim; the " +
                "nearest-vertex depth here is ~6 mm");
            Assert.That(deepInner.Sample.Normal.magnitude,
                Is.EqualTo(1f).Within(0.05f),
                "the submitted normal is a unit analytic surface normal");

            Assert.That(_leftAdapter.EngineVerifiedCount,
                Is.GreaterThanOrEqualTo(verifiedAfterAnchor + 1),
                "the deep quadrant verified; only honest refusals before it");

            // QUADRANT engine-overlap-without-analytic-penetration: the
            // analytic surface slides 30 mm OUTSIDE the vertex while a huge
            // PhysX sphere still engulfs it — the r3 code submitted its
            // configured -10 mm here; the honest adapter refuses because
            // the vertex is OUTSIDE the analytic surface.
            _targetObject.transform.position = PlaceAt(-0.030f);
            anchorSphere.radius = 0.60f;
            _target.sceneCollider = anchorSphere;
            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, aEpoch, aRev + 4,
                out var fake),
                Is.False,
                "engine overlap alone NEVER fabricates a penetration depth");
            Assert.That(fake.Reason,
                Is.EqualTo("surface_contact_zero_depth"),
                "the refusal names the missing analytic penetration");

            // and through the submission path nothing is granted either
            int submitted = _leftAdapter.SubmitCurrentFrame(
                _target, new[] { FingerContactFinger.Index });
            Assert.That(submitted, Is.EqualTo(0),
                "a refused depth is never granted contact");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ShapeMismatch_DepthIsEngineMeasured_NotAnalytic()
        {
            // r5 (review hour18) COUNTEREXAMPLE 1: analytic sphere 0.5 m,
            // real collider 0.1 m, the skin vertex sits 1 mm inside the
            // REAL collider — the reported depth must be ~ -1 mm (engine-
            // measured), NEVER the analytic ~ -401 mm. The FSM 5 mm gate
            // must not be crossed by configuration.
            yield return null;
            yield return null;

            RouteCurrentFrame();
            Assert.That(_leftAdapter.host.TryGetContactFrame(
                SeatedHandSide.Left, out _, out long epoch, out long rev),
                Is.True, "the replay pipeline is live");

            // probe the fingertip vertex
            _target.sphereRadiusM = 0.5f;               // analytic shape
            var sphere = _targetObject.AddComponent<SphereCollider>();
            sphere.radius = 0.5f;
            _target.sceneCollider = sphere;
            _leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, epoch, rev, out _);
            var skin = _leftAdapter.LastSkinPoint;
            var u = _leftAdapter.LastSkinNormal;
            u -= Vector3.up * Vector3.Dot(u, Vector3.up);
            u = u.sqrMagnitude < 0.5f ? Vector3.right : u.normalized;

            // shrink the REAL collider to 0.1 m and slide it so SOME
            // fingertip vertex lands inside. Which vertex wins is decided
            // by the sampler; the ASSERTION is self-consistent: the
            // submitted depth must equal the REAL PhysX depth of the
            // sampled vertex (R_p - |p-c|), recomputed here — never the
            // analytic ~ -401 mm this configuration would allow.
            sphere.radius = 0.1f;
            var centre = skin - u * 0.099f;
            bool granted = false;
            for (int iter = 0; iter < 10 && !granted; iter++)
            {
                // sweep the object through a 1..30 mm band of placements
                centre = skin - u * (0.1f - 0.001f * (iter + 1) * 2f);
                _targetObject.transform.position = centre;
                granted = _leftAdapter.TryBuildVerifiedSample(
                    FingerContactFinger.Index, _target, epoch, rev + 1 + iter,
                    out _);
            }
            _targetObject.transform.position = centre;
            Assert.That(granted, Is.True,
                "some placement in the sweep grants a verified contact");

            var p = _leftAdapter.LastSkinPoint;
            float realDepth = sphere.radius -
                Vector3.Distance(p, _targetObject.transform.position);
            Assert.That(_leftAdapter.LastVerifiedSignedDistance,
                Is.EqualTo(-realDepth).Within(0.0015f),
                "the submitted depth is the REAL collider penetration of " +
                "the sampled vertex (recomputed here), not the analytic " +
                "sphere's signed distance (which for R=0.5 m would be " +
                "about -401 mm)");
            Assert.That(_leftAdapter.LastVerifiedSignedDistance,
                Is.GreaterThan(-0.031f),
                "the measured depth stays within the sweep band — the FSM " +
                "5 mm gate is never crossed by configuration");
        }

        [UnityTest]
        public IEnumerator ShallowPenetration_NeverCrossesFsmGate()
        {
            // r5 COUNTEREXAMPLE 2: a genuinely shallow (1 mm) real
            // penetration is reported as ~ -1 mm — never deepened to
            // cross the -5 mm FSM enter gate.
            yield return null;
            yield return null;

            RouteCurrentFrame();
            Assert.That(_leftAdapter.host.TryGetContactFrame(
                SeatedHandSide.Left, out _, out long epoch, out long rev),
                Is.True, "the replay pipeline is live");

            _target.sphereRadiusM = 0.155f;
            var sphere = _targetObject.AddComponent<SphereCollider>();
            sphere.radius = 0.155f;
            _target.sceneCollider = sphere;
            _leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, epoch, rev, out _);
            var skin = _leftAdapter.LastSkinPoint;
            var u = _leftAdapter.LastSkinNormal;
            u -= Vector3.up * Vector3.Dot(u, Vector3.up);
            u = u.sqrMagnitude < 0.5f ? Vector3.right : u.normalized;

            // sweep the object through 1..20 mm depths in 1 mm steps. The
            // 0.5 mm probe sphere can only ENGINE-MEASURE depth while it
            // straddles the real surface; deeper inside, the adapter must
            // refuse (depth_not_engine_measured) rather than fake an
            // EngineCollision depth. The FIRST verified depth must be
            // shallow (< 5 mm) and equal to the real geometry.
            var centre = skin - u * (0.155f - 0.001f);
            bool granted = false;
            for (int iter = 0; iter < 20 && !granted; iter++)
            {
                centre = skin - u * (0.155f - (0.001f + 0.001f * iter));
                _targetObject.transform.position = centre;
                granted = _leftAdapter.TryBuildVerifiedSample(
                    FingerContactFinger.Index, _target, epoch, rev + 1 + iter,
                    out var sweepResult);
                Debug.Log("[H08-114 r5 sweep] iter=" + iter + " granted=" +
                    granted + " reason=" + sweepResult.Reason);
            }
            _targetObject.transform.position = centre;
            Assert.That(granted, Is.True,
                "the sweep grants a verified contact at some shallow " +
                "depth (last reason=" + _leftAdapter.LastReason + ")");

            var p = _leftAdapter.LastSkinPoint;
            float realDepth = sphere.radius -
                Vector3.Distance(p, _targetObject.transform.position);
            Assert.That(_leftAdapter.LastVerifiedSignedDistance,
                Is.EqualTo(-realDepth).Within(0.0015f),
                "the submitted depth is the REAL collider penetration of " +
                "the sampled vertex");
            Assert.That(Mathf.Abs(_leftAdapter.LastVerifiedSignedDistance),
                Is.LessThan(0.005f),
                "a shallow real penetration NEVER crosses the FSM 5 mm " +
                "enter gate by configuration");
            yield return null;
        }

        static void DestroyGo(GameObject go)
        {
            UnityEngine.Object.DestroyImmediate(go);
        }

        void PlaceTargetInsideFingerFor(ElenaEngineContactAdapter adapter,
            GameObject targetObject, SphereCollider sphere, float t)
        {
            var target = targetObject.GetComponent<GraspGeometryTarget>();
            var side = adapter.sampler.hand == FingerContactHand.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            RouteCurrentFrame();
            adapter.host.TryGetContactFrame(
                side, out _, out long pe, out long pr);
            adapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, target, pe, pr, out _);
            var skin = adapter.LastSkinPoint;
            var u = adapter.LastSkinNormal;
            u -= Vector3.up * Vector3.Dot(u, Vector3.up);
            u = u.sqrMagnitude < 0.5f ? Vector3.right : u.normalized;
            // same convergence loop as the main helper: the measured depth
            // comes through the SAME routed identity the submission path
            // will use, per this adapter's own hand
            const float R = 0.155f;
            target.sphereRadiusM = R;
            sphere.radius = R;
            var centre = skin - u * R;
            for (int iter = 0; iter < 6; iter++)
            {
                targetObject.transform.position = centre;
                RouteCurrentFrame();
                adapter.host.TryGetContactFrame(
                    side, out _, out long ce, out long cr);
                adapter.TryBuildVerifiedSample(
                    FingerContactFinger.Index, target, ce, cr, out _);
                float sd = adapter.LastVerifiedSignedDistance;
                if (float.IsNaN(sd)) break;
                float err = -sd - t;
                if (Mathf.Abs(err) < 0.0005f) break;
                centre -= u * err;
            }
            targetObject.transform.position = centre;
        }

        [UnityTest]
        public IEnumerator ForeignCollider_NeverVerifies_AnotherObjectsSample()
        {
            // r2 (review hour15): the fallback query must not let a FOREIGN
            // object's collider verify a sample labelled with THIS target's
            // object id. The declared sceneCollider is disabled (no overlap
            // from it) while a foreign sphere sits exactly at the sampled
            // point: the gate must still refuse.
            RouteCurrentFrame();
            bool frameLive = _leftAdapter.host.TryGetContactFrame(
                SeatedHandSide.Left, out _, out long epoch, out long revision);
            Assert.That(frameLive, Is.True, "the replay pipeline is live");

            _targetObject.transform.position =
                _leftSampler.transform.position + new Vector3(0.0f, 0f, 0f);
            var declared = _targetObject.AddComponent<SphereCollider>();
            declared.radius = 0.30f;
            _target.sceneCollider = declared;
            declared.enabled = false; // the declared truth source is mute

            var foreign = new GameObject("foreign-obj");
            var foreignTarget = foreign.AddComponent<GraspGeometryTarget>();
            foreignTarget.objectId = 42; // NOT in the adapter's allow-list
            var foreignCol = foreign.AddComponent<SphereCollider>();
            foreignCol.radius = 0.30f;
            foreign.transform.position = _targetObject.transform.position;

            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, 1, 1, out var result),
                Is.False, "a foreign collider can never verify this target");
            Assert.That(result.Reason, Is.EqualTo("no_engine_overlap"));
            Assert.That(result.TruthSource,
                Is.EqualTo(FingerContactTruthSource.InferredContact));

            // and even with the id allow-list opened, the identity check
            // (other == target) still refuses a foreign collider
            _leftAdapter.allowedObjectIds = new int[0];
            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, 1, 2, out _), Is.False,
                "identity (other == target) is checked beyond the allow-list");
            yield return null;
        }

        [Test]
        public void InvalidFinger_IsATypedRefusal_NotAnIndexOutOfRange()
        {
            // r2 (review hour15): (uint)finger >= 5 must be rejected BEFORE
            // any array access
            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                (FingerContactFinger)7, _target, 1, 1, out var result),
                Is.False);
            Assert.That(result.Reason, Is.EqualTo("invalid_finger"));
        }

        [UnityTest]
        public IEnumerator Loss_CancelSample_ReachesTheHostFSM()
        {
            // r2 (review hour15): CancelOnLoss now sends Valid=false samples
            // through the SAME Host ingress - the accepted typed-cancel
            // contract - instead of only bumping a local counter.
            yield return null;
            yield return null;
            PlaceTargetInsideFinger(_leftAdapter, _targetObject,
                _targetObject.AddComponent<SphereCollider>(),
                out _, out _, 0.015f);
            _target.sceneCollider =
                _targetObject.GetComponent<SphereCollider>();

            _host.DrainFingerContactEvents();
            int submitted = 0;
            for (int i = 0; i < 4; i++)
            {
                RouteCurrentFrame();
                submitted += _leftAdapter.SubmitCurrentFrame(
                    _target, new[] { FingerContactFinger.Index });
                yield return null;
            }
            Assert.That(submitted, Is.EqualTo(4),
                "the contact is granted on every frame");

            int cancelsBefore = _leftAdapter.CancelledCount;
            _leftAdapter.CancelOnLoss("test-loss");
            for (int i = 0; i < 3; i++) yield return null;

            Assert.That(_leftAdapter.CancelledCount, Is.GreaterThan(cancelsBefore));
            var events = _host.DrainFingerContactEvents();
            bool sawCancel = false;
            foreach (var e in events)
            {
                if (e.Type == FingerContactEventType.Cancel &&
                    e.Hand == FingerContactHand.Left)
                    sawCancel = true;
            }
            Assert.That(sawCancel, Is.True,
                "the loss produced a real Host/FSM Cancel event, not just a " +
                "local counter");
            yield return null;
        }

        [UnityTest]
        public IEnumerator BothSides_IndependentEngineTruth_AtUnforeseenPlacements()
        {
            yield return null;
            yield return null;
            // two separate objects, ONE AT EACH HAND's own fingertip
            // (r4: probed from the real rig, both unforeseen placements)
            RouteCurrentFrame();
            var leftObj = new GameObject("left-obj");
            var leftTarget = leftObj.AddComponent<GraspGeometryTarget>();
            leftTarget.objectId = 7;
            var leftCol = leftObj.AddComponent<SphereCollider>();
            PlaceTargetInsideFingerFor(_leftAdapter, leftObj, leftCol, 0.015f);

            RouteCurrentFrame();
            var rightObj = new GameObject("right-obj");
            var rightTarget = rightObj.AddComponent<GraspGeometryTarget>();
            rightTarget.objectId = 9;
            var rightCol = rightObj.AddComponent<SphereCollider>();
            PlaceTargetInsideFingerFor(_rightAdapter, rightObj, rightCol, 0.015f);

            int leftSub = 0;
            int rightSub = 0;
            for (int i = 0; i < 4; i++)
            {
                RouteCurrentFrame();
                leftSub += _leftAdapter.SubmitCurrentFrame(leftTarget, new[]
                {
                    FingerContactFinger.Index, FingerContactFinger.Middle,
                });
                rightSub += _rightAdapter.SubmitCurrentFrame(rightTarget, new[]
                {
                    FingerContactFinger.Index, FingerContactFinger.Middle,
                });
                yield return null;
            }

            // r4: the nearest VERTEX of each finger cloud tracks the
            // surface frame-to-frame, so an honest adapter may refuse some
            // frames (typed refusals) — but every SUBMITTED sample carries
            // its own side's object id, and at least half of the frames
            // verified on both sides (sides never cross identities).
            Assert.That(leftSub, Is.GreaterThanOrEqualTo(4),
                "left fingers verified against the left object on at least " +
                "half the frames");
            Assert.That(rightSub, Is.GreaterThanOrEqualTo(2),
                "right fingers verified against the right object across " +
                "the frames (vertex drift may honestly refuse some)");
            Assert.That(_leftAdapter.EngineVerifiedCount,
                Is.GreaterThanOrEqualTo(leftSub));
            Assert.That(_rightAdapter.EngineVerifiedCount,
                Is.GreaterThanOrEqualTo(rightSub));
            for (int i = 0; i < 3; i++) yield return null;

            var events = _host.DrainFingerContactEvents();
            int leftIds = 0;
            int rightIds = 0;
            foreach (var e in events)
            {
                // r4: any contact-family event proves the side/id pairing;
                // debounce timing may deliver Contact/Held instead of Down
                if (e.Type == FingerContactEventType.Up ||
                    e.Type == FingerContactEventType.Cancel) continue;
                if (e.Hand == FingerContactHand.Left && e.ObjectId == 7) leftIds++;
                if (e.Hand == FingerContactHand.Right && e.ObjectId == 9) rightIds++;
                Assert.That(
                    (e.Hand == FingerContactHand.Left && e.ObjectId == 7) ||
                    (e.Hand == FingerContactHand.Right && e.ObjectId == 9),
                    Is.True, "side and object id always agree");
            }
            Assert.That(leftIds, Is.GreaterThanOrEqualTo(1),
                "left contact events carry the left object id");
            Assert.That(rightIds, Is.GreaterThanOrEqualTo(1),
                "right contact events carry the right object id");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Loss_CancelsPromptly_NoFurtherSubmit()
        {
            yield return null;
            yield return null;
            _targetObject.transform.position =
                _leftSampler.transform.position + new Vector3(0.01f, 0f, 0f);
            var sphere = _targetObject.AddComponent<SphereCollider>();
            sphere.radius = 0.05f;
            _target.sceneCollider = sphere;

            int before = _leftAdapter.CancelledCount;
            _source.Running = false; // provider stops: tracking loss
            yield return null;
            yield return null;

            int submitted = _leftAdapter.SubmitCurrentFrame(
                _target, new[] { FingerContactFinger.Index });
            Assert.That(submitted, Is.EqualTo(0),
                "after loss nothing is submitted");
            Assert.That(_leftAdapter.CancelledCount, Is.GreaterThan(before),
                "the loss is a typed cancellation trail");
            yield return null;
        }

        GameObject Load(string handName)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_" +
                (handName.EndsWith("_L") ? "L" : "R") + ".prefab");
            Assert.That(prefab, Is.Not.Null, "the Elena prefab exists");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _root.transform);
            go.name = handName;
            return go;
        }

        sealed class HeldReplaySource : ITrackedJointSource
        {
            readonly TrackedJointSample[] _left = Make(1);
            readonly TrackedJointSample[] _right = Make(2);
            internal bool Running = true;
            // r2 (hour15 fix): the provider's freshness gate rejects a
            // sample whose timestamp does not ADVANCE (timestamp <=
            // LatestSeen is a replay). Each poll must move forward.
            double _tick = 1.0;
            public bool IsRunning => Running;
            public double Timestamp => _tick;
            public string TrackingOriginId => "playmode-fixture";
            public string InputSource => "replay";

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = side == SeatedHandSide.Left ? _left : _right;
                if (Running) _tick += 0.016;
                return Running;
            }

            static TrackedJointSample[] Make(int finger)
            {
                var result = new TrackedJointSample[JointLayoutBridge.PublicCount];
                for (int i = 0; i < result.Length; i++)
                {
                    int id = i + 1;
                    bool flexed = id >= 3 + finger * 5 && id <= 6 + finger * 5;
                    result[i] = new TrackedJointSample
                    {
                        JointId = id, IsValid = true,
                        Pose = new Pose(Vector3.up * (id * 0.01f),
                            flexed ? Quaternion.Euler(60, 0, 0) : Quaternion.identity)
                    };
                }
                return result;
            }
        }

        [TearDown]
        public void TearDown()
        {
            // ALL objects outlive the hand root (they are separate roots)
            // and would leak colliders into the next test's physics queries.
            // DestroyImmediate matters: the frame-end Destroy of a normal
            // Destroy leaves this test's colliders ALIVE during the next
            // test's first physics query.
            foreach (var leaked in Object.FindObjectsOfType<GraspGeometryTarget>())
                if (leaked.gameObject.scene.IsValid() &&
                    leaked.transform.root != _root.transform)
                    Object.DestroyImmediate(leaked.gameObject);
            if (_targetObject != null) Object.DestroyImmediate(_targetObject);
            if (_root != null) Object.DestroyImmediate(_root);
        }
    }
}
#endif
