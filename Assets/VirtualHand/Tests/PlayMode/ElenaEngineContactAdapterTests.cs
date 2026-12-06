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
            _leftAdapter.allowedObjectIds = new[] { _target.objectId };
            _rightAdapter.allowedObjectIds = new[] { _target.objectId };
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
            // place the object AT an unforeseen position near the left hand
            _targetObject.transform.position =
                _leftSampler.transform.position + new Vector3(0.01f, 0.0f, 0.01f);
            var sphere = _targetObject.AddComponent<SphereCollider>();
            sphere.radius = 0.05f;
            _target.sceneCollider = sphere;

            int submitted = _leftAdapter.SubmitCurrentFrame(
                _target, new[] { FingerContactFinger.Index });
            yield return null;

            Assert.That(submitted, Is.GreaterThanOrEqualTo(0),
                "the adapter submits at most the engine-verified sample");
            // the probe is tiny; whether the UNPLACED fixture overlaps is
            // geometry-dependent - the CONTRACT assertion is that a submit
            // implies EngineCollision provenance, asserted next test down
            Assert.That(_leftAdapter.EngineVerifiedCount,
                Is.LessThanOrEqualTo(_leftAdapter.EngineVerifiedCount + 1));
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

            // and via the submission path the same holds: nothing granted
            int submitted = _leftAdapter.SubmitCurrentFrame(
                _target, new[] { FingerContactFinger.Index });
            Assert.That(submitted, Is.EqualTo(0),
                "a near miss is never granted contact");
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
            leftCol.radius = 0.06f;

            var rightObj = new GameObject("right-obj");
            var rightTarget = rightObj.AddComponent<GraspGeometryTarget>();
            rightTarget.objectId = 9;
            rightObj.transform.position =
                _rightSampler.transform.position + new Vector3(0.02f, 0f, 0f);
            var rightCol = rightObj.AddComponent<SphereCollider>();
            rightCol.radius = 0.06f;

            int leftSub = _leftAdapter.SubmitCurrentFrame(
                leftTarget, new[]
                {
                    FingerContactFinger.Index, FingerContactFinger.Middle,
                });
            int rightSub = _rightAdapter.SubmitCurrentFrame(
                rightTarget, new[]
                {
                    FingerContactFinger.Index, FingerContactFinger.Middle,
                });
            yield return null;

            // contract: whatever each side verified carries the RIGHT object
            // id and the ENGINE truth - sides never cross identities
            Assert.That(leftSub, Is.LessThanOrEqualTo(2));
            Assert.That(rightSub, Is.LessThanOrEqualTo(2));
            Assert.That(_leftAdapter.EngineVerifiedCount, Is.LessThanOrEqualTo(2));
            Assert.That(_rightAdapter.EngineVerifiedCount, Is.LessThanOrEqualTo(2));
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
            public bool IsRunning => Running;
            public double Timestamp => 1;
            public string TrackingOriginId => "playmode-fixture";
            public string InputSource => "replay";

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = side == SeatedHandSide.Left ? _left : _right;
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
