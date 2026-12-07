#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.StreamTime;
using Neuralife.VirtualHand.Tracking;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class R12FirstPersonRuntimeTests
    {
        [UnityTest]
        public IEnumerator StandardPrefabUsesOneWriterAndBeforeRenderOnlyMovesWrists()
        {
            using var h = new StandardHands();
            yield return null;
            Assert.That(h.Pair.inputRouter, Is.SameAs(h.Router));
            Assert.That(h.Host.inputRouter, Is.SameAs(h.Router));
            Assert.That(h.Provider, Is.SameAs(h.Root.GetComponentInChildren<XRHandsPoseProvider>()));

            h.Pair.ApplyControllerSamples(Grip(.65f), Grip(.2f));
            Assert.That(h.Pair.leftHand.LastControls[4], Is.GreaterThan(h.Pair.rightHand.LastControls[4]));
            long writes = h.Router.ControlWrites(SeatedHandSide.Left);
            Assert.That(writes, Is.GreaterThan(0));
            var prior = h.Pair.leftHand.LastControls[4];
            var bone = h.Pair.leftHand.GetComponentsInChildren<Transform>(true).First(
                joint => ElenaNativeRigProfile.MatchesBone(joint.name, "index_01"));
            var priorBone = bone.localRotation;

            h.Pair.ApplyBeforeRenderWristSamples(Grip(.05f, -.41f), Grip(.9f));
            Assert.That(h.Pair.leftWrist.transform.position.x, Is.EqualTo(-.41f).Within(.001f));
            var driver = h.Pair.leftHand;
            driver.SetControls(driver.ProfileFist);
            driver.UpdateControls(driver.ProfileOpen, .08f, 1f);
            driver.ResetControls();
            driver.ResolveGloveThumbContact(-1f);
            Assert.That(driver.CacheBones(), Is.False);
            h.Router.RouteInput(.016f);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.EqualTo(writes));
            Assert.That(driver.LastControls[4], Is.EqualTo(prior));
            Assert.That(Quaternion.Angle(priorBone, bone.localRotation), Is.LessThan(.01f));

            h.Host.IsEnabled = false;
            h.Pair.ApplyBeforeRenderWristSamples(Grip(.9f), Grip(.9f));
            Assert.That(h.Pair.leftWrist.visualRoot.gameObject.activeInHierarchy, Is.False);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.EqualTo(writes));
            h.Host.IsEnabled = true;
            h.Pair.ApplyControllerSamples(Grip(.7f), default);
            Assert.That(h.Pair.leftWrist.visualRoot.gameObject.activeInHierarchy, Is.True);
        }

        [UnityTest]
        public IEnumerator RealUpdateAcceptsBothSidesAndExplicitSameSourceEpochs()
        {
            using var h = new StandardHands();
            var transitions = new List<(SeatedHandSide, long, bool)>();
            h.Router.TrackingChanged += (side, epoch, active) => transitions.Add((side, epoch, active));
            h.Host.SetTrackedSource(h.Source);
            h.Source.Emit(20, left: true, right: true);
            yield return null;
            yield return null;
            Assert.That(h.Router.ActiveProviderLeft, Is.SameAs(h.Provider));
            Assert.That(h.Router.ActiveProviderRight, Is.SameAs(h.Provider));
            Assert.That(h.Pair.LeftSource, Is.EqualTo(ControllerHandPair.PoseSource.Tracked));
            Assert.That(h.Pair.leftHand.LastControls[4], Is.GreaterThan(.3f));
            Assert.That(h.Pair.rightHand.LastControls[8], Is.GreaterThan(.3f));

            h.Source.Emit(19, left: true);
            // Reading the other side can observe a hardware epoch change. It must
            // not relabel the left packet that was already read in its old epoch.
            h.Source.AfterReadingRight = () => h.Source.LeftGeneration++;
            h.Tick();
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Left), Is.EqualTo(1));
            h.Tick();
            Assert.That(h.Router.ActiveProviderLeft, Is.Null);
            Assert.That(h.Router.ActiveProviderRight, Is.SameAs(h.Provider));
            h.Source.Emit(5, left: true);
            h.Tick();
            h.Tick();
            h.Source.LeftGeneration++;
            h.Tick();
            h.Source.Emit(1, left: true);
            h.Tick();
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Left), Is.EqualTo(3));
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Right), Is.EqualTo(1));
            Assert.That(transitions.Where(item => item.Item1 == SeatedHandSide.Left).Select(x => (x.Item2,x.Item3)),
                Is.EqualTo(new[] { (1L, true), (1L, false), (2L, true), (2L, false), (3L, true) }));
            Assert.That(transitions.Count(item => item.Item1 == SeatedHandSide.Right), Is.EqualTo(1));

            h.Clock.Advance(.251);
            h.Tick(Grip(.55f));
            Assert.That(h.Pair.LeftSource, Is.EqualTo(ControllerHandPair.PoseSource.Controller));
            Assert.That(h.Router.ActiveProviderLeft, Is.Null);
            Assert.That(h.Pair.leftWrist.transform.position.x, Is.EqualTo(-.2f).Within(.001f));
        }

        [UnityTest]
        public IEnumerator IndependentRetargetingModeRoutesOneJointToItsOwnControl()
        {
            using var h = new StandardHands();
            h.Provider.retargetingMode = HandJointRetargetingMode.IndependentJointAngles;
            h.Host.SetTrackedSource(h.Source);
            h.Source.EmitJointBend(20, (int)TrackedJoint.IndexIntermediate, 45f);
            yield return null;
            yield return null;

            Assert.That(h.Router.ActiveProviderLeft, Is.SameAs(h.Provider));
            Assert.That(h.Pair.LeftSource, Is.EqualTo(ControllerHandPair.PoseSource.Tracked));
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.GreaterThan(0));
            Assert.That(h.Pair.leftHand.LastControls[5], Is.EqualTo(0.5f).Within(0.02f),
                "the tracked IndexIntermediate segment bend must reach only its PIP channel");
            Assert.That(h.Pair.leftHand.LastControls[4], Is.EqualTo(0f).Within(0.02f));
            Assert.That(h.Pair.leftHand.LastControls[6], Is.EqualTo(0f).Within(0.02f));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(
                FindObjectsSortMode.None), Has.Length.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator IndependentRetargetingModeDrivesBothElenaHandsWithoutCrossTalk()
        {
            using var h = new StandardHands();
            h.Provider.retargetingMode = HandJointRetargetingMode.IndependentJointAngles;
            h.Host.SetTrackedSource(h.Source);
            h.Source.EmitJointBend(21, SeatedHandSide.Left,
                (int)TrackedJoint.IndexIntermediate, 45f);
            h.Source.EmitJointBend(21, SeatedHandSide.Right,
                (int)TrackedJoint.MiddleIntermediate, 36f);

            Transform leftPip = h.Pair.leftHand.GetComponentsInChildren<Transform>(true)
                .First(joint => ElenaNativeRigProfile.MatchesBone(joint.name, "index_02"));
            Transform rightPip = h.Pair.rightHand.GetComponentsInChildren<Transform>(true)
                .First(joint => ElenaNativeRigProfile.MatchesBone(joint.name, "middle_02"));
            Quaternion leftBefore = leftPip.localRotation;
            Quaternion rightBefore = rightPip.localRotation;

            float deadline = Time.realtimeSinceStartup + 5f;
            while ((Quaternion.Angle(leftBefore, leftPip.localRotation) <= 0.05f ||
                    Quaternion.Angle(rightBefore, rightPip.localRotation) <= 0.05f) &&
                   Time.realtimeSinceStartup < deadline)
            {
                long leftWrites = h.Router.ControlWrites(SeatedHandSide.Left);
                long rightWrites = h.Router.ControlWrites(SeatedHandSide.Right);
                yield return null;
                Assert.That(h.Router.ControlWrites(SeatedHandSide.Left) - leftWrites,
                    Is.InRange(0, 1), "left production writer exceeded one call in a frame");
                Assert.That(h.Router.ControlWrites(SeatedHandSide.Right) - rightWrites,
                    Is.InRange(0, 1), "right production writer exceeded one call in a frame");
            }

            Assert.That(h.Router.ActiveProviderLeft, Is.SameAs(h.Provider));
            Assert.That(h.Router.ActiveProviderRight, Is.SameAs(h.Provider));
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Left), Is.EqualTo(1));
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Right), Is.EqualTo(1));
            Assert.That(h.Pair.leftHand.LastControls[5], Is.EqualTo(0.5f).Within(0.02f));
            Assert.That(h.Pair.leftHand.LastControls[9], Is.EqualTo(0f).Within(0.02f));
            Assert.That(h.Pair.rightHand.LastControls[5], Is.EqualTo(0f).Within(0.02f));
            Assert.That(h.Pair.rightHand.LastControls[9], Is.EqualTo(0.4f).Within(0.02f));
            Assert.That(Quaternion.Angle(leftBefore, leftPip.localRotation), Is.GreaterThan(0.05f));
            Assert.That(Quaternion.Angle(rightBefore, rightPip.localRotation), Is.GreaterThan(0.05f));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(
                FindObjectsSortMode.None), Has.Length.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator MeasuredContactOnlyCancelsOnceAndRequiresSeparationAfterLoss()
        {
            using var h = new StandardHands();
            yield return null;
            h.Source.Label = "device"; // Simulated trusted-device adapter; no native device is used.
            h.Host.SetTrackedSource(h.Source);
            h.Source.Emit(1, left: true);
            h.Tick();
            Assert.That(h.Host.TryGetContactFrame(SeatedHandSide.Left, out _, out _, out _), Is.False,
                "A display source cannot promote itself by spoofing its label.");

            h.Host.SetTrackedSource(h.Source, trustedDevice: true);
            h.Source.Emit(2, left: true, right: true);
            h.Tick();
            Assert.That(h.Submit(FingerContactHand.Left), Is.True);
            Assert.That(h.Submit(FingerContactHand.Left), Is.False, "One sample cannot advance debounce twice.");
            Assert.That(h.Submit(FingerContactHand.Right), Is.True);

            h.Tick();
            Assert.That(h.Submit(FingerContactHand.Left), Is.False, "Held visual poses cannot acquire contact.");
            h.Source.Emit(3, left: true, right: true);
            h.Tick();
            Assert.That(h.Submit(FingerContactHand.Left), Is.True);
            Assert.That(h.Submit(FingerContactHand.Right), Is.True);
            Assert.That(h.Host.DrainFingerContactEvents().Count(x => x.Type == FingerContactEventType.Down), Is.EqualTo(2));

            h.Source.LeftGeneration++;
            h.Source.Emit(.5, left: true);
            h.Tick();
            Assert.That(h.Submit(FingerContactHand.Left), Is.False, "Recovery inside the same object must stay disarmed.");
            var cancelled = h.Host.DrainFingerContactEvents();
            Assert.That(cancelled.Select(x => (x.Hand, x.Type)).ToArray(),
                Is.EqualTo(new[] { (FingerContactHand.Left, FingerContactEventType.Cancel) }));
            h.Tick();
            Assert.That(h.Host.DrainFingerContactEvents(), Is.Empty);

            h.Source.Emit(.51, left: true);
            h.Tick();
            Assert.That(h.Submit(FingerContactHand.Left, .01f), Is.False, "Separation rearms without emitting an edge.");
            h.Source.Emit(.52, left: true);
            h.Tick();
            Assert.That(h.Submit(FingerContactHand.Left), Is.True);
            h.Source.Emit(.53, left: true);
            h.Tick();
            Assert.That(h.Submit(FingerContactHand.Left), Is.True);
            Assert.That(h.Host.DrainFingerContactEvents().Count(x => x.Type == FingerContactEventType.Down), Is.EqualTo(1));

            h.Source.Emit(.54, left: true, validIndex: false);
            h.Tick();
            Assert.That(h.Submit(FingerContactHand.Left), Is.False);
            Assert.That(h.Host.DrainFingerContactEvents().Single().Type, Is.EqualTo(FingerContactEventType.Cancel));
        }

        [UnityTest]
        public IEnumerator MirroredHandDisplaysAnatomyWithoutIndependentContactAuthority()
        {
            using var h = new StandardHands();
            string key = "R12.Mirror." + System.Guid.NewGuid().ToString("N");
            try
            {
                h.Pair.enabled = false;
                var settings = SeatedHandSettings.CreateDefaults();
                settings.operatingHand = SeatedHandSide.Left;
                settings.displayMode = SeatedHandDisplayMode.Mirror;
                Assert.That(settings.Save(key), Is.True);
                var serialized = new SerializedObject(h.Pair);
                serialized.FindProperty("seatedHandSettingsPlayerPrefsKey").stringValue = key;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                h.Pair.sagittalPlane = h.Origin.transform;
                h.Pair.enabled = true;
                yield return null;

                h.Source.Label = "device";
                h.Host.SetTrackedSource(h.Source, trustedDevice: true);
                h.Source.Emit(1, left: true, right: true);
                h.Tick();
                Assert.That(h.Pair.RightSource, Is.EqualTo(ControllerHandPair.PoseSource.Mirror));
                Assert.That(h.Pair.rightWrist.visualRoot.gameObject.activeInHierarchy, Is.True);
                Assert.That(h.Pair.rightWrist.transform.position.x, Is.EqualTo(.15f).Within(.001f));
                Assert.That(h.Pair.rightHand.LastControls[4], Is.EqualTo(h.Pair.leftHand.LastControls[4]));
                Assert.That(h.Pair.rightHand.LastControls[8], Is.EqualTo(h.Pair.leftHand.LastControls[8]));
                Assert.That(h.Router.ActiveProviderRight, Is.Null);
                Assert.That(h.Submit(FingerContactHand.Right), Is.False);
                Assert.That(h.Submit(FingerContactHand.Left), Is.True);

                h.Source.Label = "predicted";
                h.Source.Emit(2, left: true);
                h.Tick();
                Assert.That(h.Submit(FingerContactHand.Left), Is.False);
            }
            finally
            {
                PlayerPrefs.DeleteKey(key);
            }
        }

        [UnityTest]
        public IEnumerator K13IntentMovesAuthoredRigThroughOwnerAndExpiresWithoutContact()
        {
            using var h = new StandardHands();
            yield return null;
            h.Host.ConfigureIntent(Resources.Load<TextAsset>("Control/H15SyntheticBasis"));
            h.Pair.ApplyControllerSamples(Grip(0f), Grip(0f));
            long rightWrites = h.Router.ControlWrites(SeatedHandSide.Right);
            var bone = h.Pair.leftHand.GetComponentsInChildren<Transform>(true).First(
                x => ElenaNativeRigProfile.MatchesBone(x.name, "index_01"));
            var before = bone.localRotation;
            Assert.That(h.Host.TrySubmitIntent(SeatedHandSide.Left, 1, new[] { .4f, -.6f }, null, 0, out var result), Is.True);
            Assert.That(result.IsSyntheticBasis, Is.True);
            Assert.That(h.Host.TrySubmitIntent(SeatedHandSide.Left, 1, new[] { 10f }, null, 0, out _), Is.False);
            h.Router.RouteInput(.016f);
            Assert.That(h.Pair.leftHand.LastControls, Is.EqualTo(result.FinalOutput));
            Assert.That(Quaternion.Angle(before, bone.localRotation), Is.GreaterThan(1f));
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Right), Is.EqualTo(rightWrites));
            Assert.That(h.Router.ActiveProviderLeft.SourceCategory, Is.EqualTo("inferred"));
            Assert.That(h.Submit(FingerContactHand.Left), Is.False);
            yield return new WaitForSecondsRealtime(.28f);
            h.Pair.ApplyControllerSamples(Grip(0f), Grip(0f));
            Assert.That(h.Router.ActiveProviderLeft, Is.Null);
            Assert.That(h.Pair.leftHand.LastControls, Is.EqualTo(h.Pair.leftHand.ProfileOpen));
        }

        [UnityTest]
        public IEnumerator K13HostFeedsConfirmedHandoverAndEpochCancellation()
        {
            using var h = new StandardHands();
            yield return null;
            h.Source.Label = "device"; // Explicitly trusted software fixture.
            h.Host.SetTrackedSource(h.Source, trustedDevice: true);

            for (int frame = 1; frame <= 4; frame++)
            {
                h.Source.Emit(frame, left: true, right: true);
                h.Tick();
                var hand = frame <= 2 ? FingerContactHand.Left : FingerContactHand.Right;
                Assert.That(h.Submit(hand, finger: FingerContactFinger.Thumb), Is.True);
                Assert.That(h.Submit(hand), Is.True);
                h.Host.DrainFingerContactEvents();
            }
            var pending = h.Host.DrainGraspTransitions();
            Assert.That(pending.Select(x => x.Type), Is.EqualTo(new[]
                { GraspTransitionType.GraspAcquired, GraspTransitionType.HandoverPending }));
            Assert.That(h.Host.TryGetGraspOwner(1, out var owner) && owner == FingerContactHand.Left, Is.True);

            for (int frame = 5; frame <= 6; frame++)
            {
                h.Source.Emit(frame, left: true, right: true);
                h.Tick();
                Assert.That(h.Submit(FingerContactHand.Left, .015f, FingerContactFinger.Thumb), Is.True);
            }
            Assert.That(h.Host.DrainGraspTransitions().Single().Type, Is.EqualTo(GraspTransitionType.HandoverCompleted));
            Assert.That(h.Host.TryGetGraspOwner(1, out owner) && owner == FingerContactHand.Right, Is.True);
            h.Host.SetTrackedSource(null);
            Assert.That(h.Host.DrainGraspTransitions().Single().Type, Is.EqualTo(GraspTransitionType.GraspCancelled));
            Assert.That(h.Host.TryGetGraspOwner(1, out _), Is.False);
        }

        static ControllerHandPair.GripSample Grip(float grip, float x = -.2f) =>
            new ControllerHandPair.GripSample
            {
                tracked = true,
                grip = grip,
                pose = new Pose(new Vector3(x, 1f, .4f), Quaternion.identity)
            };

        sealed class StandardHands : System.IDisposable
        {
            internal readonly GameObject Origin = new GameObject("R12 authored tracking space");
            internal readonly GameObject Root;
            internal readonly VirtualHandHost Host;
            internal readonly ControllerHandPair Pair;
            internal readonly HandInputRouter Router;
            internal readonly XRHandsPoseProvider Provider;
            internal readonly ManualHandStreamClock Clock = new ManualHandStreamClock();
            internal readonly EpochSource Source = new EpochSource();

            internal StandardHands()
            {
                const string path = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(asset, Is.Not.Null);
                Root = Object.Instantiate(asset, Origin.transform);
                Host = Root.GetComponent<VirtualHandHost>();
                Pair = Root.GetComponent<ControllerHandPair>();
                Router = Root.GetComponent<HandInputRouter>();
                Provider = Router.TrackedSource;
                Provider.SetStreamClock(Clock);

                // Ignore a local user's saved hardware calibration while exercising the authored rig.
                Pair.enabled = false;
                var serialized = new SerializedObject(Pair);
                serialized.FindProperty("seatedHandSettingsPlayerPrefsKey").stringValue = "";
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Pair.enabled = true;
            }

            internal void Tick(ControllerHandPair.GripSample left = default)
            {
                Provider.PollFromSource();
                Pair.ApplyControllerSamples(left, default);
            }

            internal bool Submit(FingerContactHand hand, float distance = -.02f,
                                 FingerContactFinger finger = FingerContactFinger.Index)
            {
                var side = hand == FingerContactHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
                if (!Host.TryGetContactFrame(side, out _, out long epoch, out long revision))
                    return false;
                return Host.SubmitFingerContact(new FingerContactSample
                {
                    Hand = hand, Finger = finger, ObjectId = 1,
                    SignedDistance = distance, Normal = Vector3.up, Valid = true,
                }, epoch, revision);
            }

            public void Dispose() => Object.Destroy(Origin);
        }

        sealed class EpochSource : ITrackedJointEpochSource
        {
            TrackedJointSample[] _left, _right;
            public long LeftGeneration;
            public System.Action AfterReadingRight;
            public string Label = "replay";
            public double Timestamp { get; private set; }
            public bool IsRunning => true;
            public string TrackingOriginId => "r12-fixture";
            public string InputSource => Label;
            public long GetSourceEpoch(SeatedHandSide side) => side == SeatedHandSide.Left ? LeftGeneration : 0;

            public void Emit(double time, bool left = false, bool right = false, bool validIndex = true)
            {
                Timestamp = time;
                if (left) _left = Make(1, -.15f, validIndex);
                if (right) _right = Make(2, .15f, true);
            }

            public void EmitJointBend(double time, int jointId, float angleDeg)
                => EmitJointBend(time, SeatedHandSide.Left, jointId, angleDeg);

            public void EmitJointBend(double time, SeatedHandSide side,
                                      int jointId, float angleDeg)
            {
                if (jointId < HandJointRetargeter.FirstRealJointId ||
                    jointId > HandJointRetargeter.LastRealJointId)
                    throw new System.ArgumentOutOfRangeException(nameof(jointId));
                Timestamp = time;
                TrackedJointSample[] joints = side == SeatedHandSide.Left
                    ? Make(1, -.15f, true) : Make(2, .15f, true);
                for (int i = 0; i < joints.Length; i++)
                {
                    Pose neutral = joints[i].Pose;
                    neutral.rotation = Quaternion.identity;
                    joints[i].Pose = neutral;
                }
                int tipJointId = jointId <= (int)TrackedJoint.ThumbTip
                    ? (int)TrackedJoint.ThumbTip
                    : (int)TrackedJoint.IndexMetacarpal +
                      ((jointId - (int)TrackedJoint.IndexMetacarpal) / 5) * 5 + 4;
                Vector3 pivot = joints[jointId - 1].Pose.position;
                Quaternion bend = Quaternion.AngleAxis(angleDeg, Vector3.forward);
                for (int id = jointId + 1; id <= tipJointId; id++)
                {
                    Pose pose = joints[id - 1].Pose;
                    pose.position = pivot + bend * (pose.position - pivot);
                    joints[id - 1].Pose = pose;
                }
                if (side == SeatedHandSide.Left)
                    _left = joints;
                else
                    _right = joints;
            }

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                if (side == SeatedHandSide.Left)
                {
                    samples = _left;
                    _left = null;
                }
                else
                {
                    samples = _right;
                    _right = null;
                    var callback = AfterReadingRight;
                    AfterReadingRight = null;
                    callback?.Invoke();
                }
                return samples != null;
            }

            static TrackedJointSample[] Make(int finger, float x, bool validIndex)
            {
                var result = new TrackedJointSample[JointLayoutBridge.PublicCount];
                for (int i = 0; i < result.Length; i++)
                {
                    int id = i + 1;
                    bool flexed = id >= 3 + finger * 5 && id <= 6 + finger * 5;
                    result[i] = new TrackedJointSample
                    {
                        JointId = id, IsValid = validIndex || id != (int)TrackedJoint.IndexTip,
                        Pose = new Pose(new Vector3(x, 1f + id * .01f, .4f),
                            flexed ? Quaternion.Euler(55, 0, 0) : Quaternion.identity)
                    };
                }
                return result;
            }
        }
    }
}
#endif
