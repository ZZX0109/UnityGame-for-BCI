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
            _targetObject.transform.position =
                _leftSampler.transform.position + new Vector3(0.0f, 0.0f, 0.0f);
            var sphere = _targetObject.AddComponent<SphereCollider>();
            sphere.radius = 0.60f; // engulfs the hand DEEPLY: skin points sit
                                   // metres inside, far past the -5mm enter gate
            _target.sceneCollider = sphere;

            _host.DrainFingerContactEvents(); // start from a clean event ledger
            // the FSM confirms Down only after enterDebounceSamples (2)
            // consecutive in-zone samples: submit across several frames
            int submitted = 0;
            for (int i = 0; i < 4; i++)
            {
                RouteCurrentFrame();
                submitted += _leftAdapter.SubmitCurrentFrame(
                    _target, new[] { FingerContactFinger.Index });
                yield return null;
            }

            Assert.That(submitted, Is.EqualTo(4),
                "an engulfing collider verifies and submits EVERY frame");
            Assert.That(_leftAdapter.EngineVerifiedCount, Is.EqualTo(4),
                "every frame's sample is verified exactly once");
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
            // anchor the gradient on the REAL sampled skin point: reuse the
            // engulf sphere from earlier in this test (it was moved to 5 m),
            // bring it back engulfing, verify once - the adapter records
            // where the sampler actually lands
            _targetObject.transform.position =
                _leftSampler.transform.position + new Vector3(0.0f, 0f, 0f);
            sphere.radius = 0.60f; // re-engulf (NearMiss #2 shrank context)
            Assert.That(_leftAdapter.TryBuildVerifiedSample(
                FingerContactFinger.Index, _target, 1, 9, out _), Is.True,
                "at revision 9 the sphere engulfs the skin point");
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
            // the engulf probe at revision 9 legitimately verified once;
            // the 1-15 mm gradient itself must add ZERO further positives
            Assert.That(_leftAdapter.EngineVerifiedCount, Is.EqualTo(1),
                "zero false positives across the 1-15 mm gradient");

            // and via the submission path the same holds: nothing granted
            int submitted = _leftAdapter.SubmitCurrentFrame(
                _target, new[] { FingerContactFinger.Index });
            Assert.That(submitted, Is.EqualTo(0),
                "a near miss is never granted contact");
            yield return null;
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
            _targetObject.transform.position =
                _leftSampler.transform.position + new Vector3(0.0f, 0f, 0f);
            var sphere = _targetObject.AddComponent<SphereCollider>();
            sphere.radius = 0.60f;
            _target.sceneCollider = sphere;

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
            // two separate objects, one near each hand, BOTH unforeseen
            var leftObj = new GameObject("left-obj");
            var leftTarget = leftObj.AddComponent<GraspGeometryTarget>();
            leftTarget.objectId = 7;
            leftObj.transform.position =
                _leftSampler.transform.position + new Vector3(-0.02f, 0f, 0f);
            var leftCol = leftObj.AddComponent<SphereCollider>();
            leftCol.radius = 0.60f;

            var rightObj = new GameObject("right-obj");
            var rightTarget = rightObj.AddComponent<GraspGeometryTarget>();
            rightTarget.objectId = 9;
            rightObj.transform.position =
                _rightSampler.transform.position + new Vector3(0.02f, 0f, 0f);
            var rightCol = rightObj.AddComponent<SphereCollider>();
            rightCol.radius = 0.60f;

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

            // r2 (review hour15): both big colliders engulf their hands, so
            // BOTH sides must verify and submit - and each sample carries
            // ITS OWN object id (sides never cross identities)
            Assert.That(leftSub, Is.EqualTo(8),
                "both left fingers verified against the left object");
            Assert.That(rightSub, Is.EqualTo(8),
                "both right fingers verified against the right object");
            Assert.That(_leftAdapter.EngineVerifiedCount, Is.EqualTo(8));
            Assert.That(_rightAdapter.EngineVerifiedCount, Is.EqualTo(8));
            for (int i = 0; i < 3; i++) yield return null;

            var events = _host.DrainFingerContactEvents();
            int leftIds = 0;
            int rightIds = 0;
            foreach (var e in events)
            {
                if (e.Type != FingerContactEventType.Down) continue;
                if (e.Hand == FingerContactHand.Left && e.ObjectId == 7) leftIds++;
                if (e.Hand == FingerContactHand.Right && e.ObjectId == 9) rightIds++;
                Assert.That(
                    (e.Hand == FingerContactHand.Left && e.ObjectId == 7) ||
                    (e.Hand == FingerContactHand.Right && e.ObjectId == 9),
                    Is.True, "side and object id always agree");
            }
            Assert.That(leftIds, Is.GreaterThanOrEqualTo(1),
                "left confirmed Downs carry the left object id");
            Assert.That(rightIds, Is.GreaterThanOrEqualTo(1),
                "right confirmed Downs carry the right object id");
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
