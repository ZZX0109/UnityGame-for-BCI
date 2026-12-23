#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Neuralife.VirtualHand.StreamTime;
using Neuralife.VirtualHand.Tracking;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class AuthorizedManualIngressPlayModeTests
    {
        [UnityTest]
        public IEnumerator RealElenaBonesUsePerLaneAuthorityAndOneWriterPerFrame()
        {
            using var h = new RuntimeFixture();
            yield return null;

            Transform leftIndex = Bone(h.Pair.leftHand, "index_01");
            Transform leftMiddle = Bone(h.Pair.leftHand, "middle_01");
            Transform rightMiddle = Bone(h.Pair.rightHand, "middle_01");
            Quaternion leftIndexBefore = leftIndex.localRotation;
            Quaternion leftMiddleBefore = leftMiddle.localRotation;
            Quaternion rightMiddleBefore = rightMiddle.localRotation;

            var manual = h.Authorize(AuthorizedHandInputSource.Manual, "play.manual");
            var replay = h.Authorize(AuthorizedHandInputSource.Replay, "play.replay");
            float[] manualIndex = Controls(h.Pair.leftHand, 4, 5, 6);
            float[] replayMiddleLeft = Controls(h.Pair.leftHand, 8, 9, 10);
            float[] replayMiddleRight = Controls(h.Pair.rightHand, 8, 9, 10);
            h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "play.manual", 1, 1, 1d,
                manualIndex));
            h.Submit(replay, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Replay, "play.replay", 1, 1, 1d,
                replayMiddleLeft));
            h.Submit(replay, Frame(SeatedHandSide.Right,
                AuthorizedHandInputSource.Replay, "play.replay", 1, 1, 1d,
                replayMiddleRight));

            // Batchmode can advance with sub-millisecond deltaTime. Wait for a
            // measured control displacement (bounded by one real second) instead
            // of assuming a fixed frame count, while auditing the one-writer
            // invariant on every production step.
            double deadline = Time.realtimeSinceStartupAsDouble + 1d;
            do
            {
                long leftBefore = h.Router.ControlWrites(SeatedHandSide.Left);
                long rightBefore = h.Router.ControlWrites(SeatedHandSide.Right);
                yield return null;
                Assert.That(h.Router.ControlWrites(SeatedHandSide.Left) - leftBefore,
                    Is.InRange(0, 1), "left production writer exceeded one call in a frame");
                Assert.That(h.Router.ControlWrites(SeatedHandSide.Right) - rightBefore,
                    Is.InRange(0, 1), "right production writer exceeded one call in a frame");
            }
            while ((h.Pair.leftHand.LastControls[4] < 0.01f ||
                    h.Pair.rightHand.LastControls[8] < 0.01f) &&
                   Time.realtimeSinceStartupAsDouble < deadline);

            Assert.That(h.Pair.leftHand.LastControls[4], Is.GreaterThanOrEqualTo(0.01f));
            Assert.That(h.Pair.leftHand.LastControls[8], Is.EqualTo(0f).Within(1e-6f),
                "Replay must not replace the higher-authority Manual lane.");
            Assert.That(h.Pair.rightHand.LastControls[8], Is.GreaterThanOrEqualTo(0.01f));
            Assert.That(Quaternion.Angle(leftIndexBefore, leftIndex.localRotation),
                Is.GreaterThan(0.05f));
            Assert.That(Quaternion.Angle(leftMiddleBefore, leftMiddle.localRotation),
                Is.LessThan(0.05f));
            Assert.That(Quaternion.Angle(rightMiddleBefore, rightMiddle.localRotation),
                Is.GreaterThan(0.05f));

            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var left);
            Assert.That(left.Source, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(left.Lanes.Single(x => x.Source ==
                left.Source).Authority, Is.EqualTo(800));
            Assert.That(left.Lanes.Single(x =>
                x.Source == AuthorizedHandInputSource.Replay).Routed, Is.True);
        }

        [UnityTest]
        public IEnumerator TrustedDevicePreemptsRevokesContactAndRequiresFreshRecovery()
        {
            using var h = new RuntimeFixture();
            yield return null;
            var manual = h.Authorize(AuthorizedHandInputSource.Manual, "play.manual");
            h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "play.manual", 4, 1, 1d,
                Controls(h.Pair.leftHand, 4, 5, 6)));
            yield return null;
            Assert.That(h.Host.TryGetContactFrame(SeatedHandSide.Left,
                out _, out _, out _), Is.False);

            h.Host.SetTrackedSource(h.Source, trustedDevice: true);
            h.Source.Emit(2d, SeatedHandSide.Left);
            long beforeDevice = h.Router.ControlWrites(SeatedHandSide.Left);
            yield return null;
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left) - beforeDevice,
                Is.InRange(0, 1));
            Assert.That(h.Host.TryGetContactFrame(SeatedHandSide.Left,
                out var measured, out _, out _), Is.True);
            Assert.That(measured.inputSource, Is.EqualTo("device"));
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var device);
            Assert.That(device.Source, Is.EqualTo(AuthorizedHandInputSource.Device));
            Assert.That(device.Lanes.Single(x =>
                x.Source == AuthorizedHandInputSource.Device).Routed, Is.True);

            h.Source.Running = false;
            yield return null;
            Assert.That(h.Host.TryGetContactFrame(SeatedHandSide.Left,
                out _, out _, out _), Is.False,
                "Contact authority must disappear with the measured device lease.");
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var lost);
            Assert.That(lost.Lanes.Single(x =>
                x.Source == AuthorizedHandInputSource.Device).Active, Is.False);

            Assert.That(h.Host.TrySubmitAuthorizedInput(manual,
                Frame(SeatedHandSide.Left, AuthorizedHandInputSource.Manual,
                    "play.manual", 4, 2, 3d, Controls(h.Pair.leftHand, 4)), out var stale), Is.False);
            Assert.That(stale.Refusal, Is.EqualTo(AuthorizedHandInputRefusal.StaleEpoch));
            h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "play.manual", 5, 1, 3d,
                Controls(h.Pair.leftHand, 4)));
            yield return null;
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var recovered);
            Assert.That(recovered.Source, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(recovered.RoutedEpoch, Is.EqualTo(5));
            Assert.That(h.Host.TryGetContactFrame(SeatedHandSide.Left,
                out _, out _, out _), Is.False);
        }

        [UnityTest]
        public IEnumerator MirrorDisplayCannotCreateAControllerShadowOverAuthorizedRightLane()
        {
            using var h = new RuntimeFixture();
            yield return null;
            SetPrivate(h.Pair, "hasSavedSeatedSettings", true);
            SetPrivate(h.Pair, "operatingHand", SeatedHandSide.Left);
            SetPrivate(h.Pair, "displayMode", SeatedHandDisplayMode.Mirror);

            var manual = h.Authorize(AuthorizedHandInputSource.Manual, "mirror.manual");
            var replay = h.Authorize(AuthorizedHandInputSource.Replay, "mirror.replay");
            h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "mirror.manual", 1, 1, 1d,
                Controls(h.Pair.leftHand, 4, 5, 6)));
            h.Submit(replay, Frame(SeatedHandSide.Right,
                AuthorizedHandInputSource.Replay, "mirror.replay", 1, 1, 1d,
                Controls(h.Pair.rightHand, 8, 9, 10)));
            for (int i = 0; i < 8; i++)
                yield return null;

            Assert.That(h.Pair.leftHand.LastControls[4], Is.GreaterThan(0f));
            Assert.That(h.Pair.rightHand.LastControls[8], Is.GreaterThan(0f));
            Assert.That(h.Pair.rightHand.LastControls[4], Is.EqualTo(0f).Within(1e-6f));
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Right, out var right);
            Assert.That(right.Source, Is.EqualTo(AuthorizedHandInputSource.Replay));
        }

        [UnityTest]
        public IEnumerator UntrustedDeviceLabelNeverCreatesDeviceLaneOrContact()
        {
            using var h = new RuntimeFixture();
            yield return null;
            h.Host.SetTrackedSource(h.Source, trustedDevice: false);
            h.Source.Emit(1d, SeatedHandSide.Left);
            yield return null;

            Assert.That(h.Host.TryGetContactFrame(SeatedHandSide.Left,
                out _, out _, out _), Is.False);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var snapshot);
            Assert.That(snapshot.Source,
                Is.Not.EqualTo(AuthorizedHandInputSource.Device));
            Assert.That(snapshot.Lanes.Single(x =>
                x.Source == AuthorizedHandInputSource.Device).Active, Is.False);
        }

        static AuthorizedHandInputFrame Frame(
            SeatedHandSide side, AuthorizedHandInputSource source, string sourceId,
            long epoch, long revision, double timestamp, float[] controls)
        {
            Vector3 wrist = side == SeatedHandSide.Left
                ? new Vector3(-0.18f, 0.05f, 0.35f)
                : new Vector3(0.18f, 0.05f, 0.35f);
            return new AuthorizedHandInputFrame(side, source, sourceId, epoch,
                revision, timestamp, controls, true, wrist, Quaternion.identity);
        }

        static float[] Controls(HandRigDriver driver, params int[] active)
        {
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.LastControls, Is.Not.Null);
            Assert.That(driver.LastControls.Length, Is.EqualTo(20));
            var controls = (float[])driver.LastControls.Clone();
            foreach (int index in active)
                controls[index] = 1f;
            return controls;
        }

        static Transform Bone(HandRigDriver driver, string name)
        {
            Transform bone = driver.GetComponentsInChildren<Transform>(true)
                .First(x => ElenaNativeRigProfile.MatchesBone(x.name, name));
            Assert.That(bone, Is.Not.Null);
            return bone;
        }

        static void SetPrivate(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, fieldName);
            field.SetValue(target, value);
        }

        sealed class RuntimeFixture : IDisposable
        {
            const string PrefabPath =
                "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

            public readonly GameObject Origin = new GameObject("H15 runtime origin");
            public readonly GameObject Root;
            public readonly VirtualHandHost Host;
            public readonly ControllerHandPair Pair;
            public readonly HandInputRouter Router;
            public readonly XRHandsPoseProvider Provider;
            public readonly ManualHandStreamClock Clock = new ManualHandStreamClock();
            public readonly DeviceSource Source = new DeviceSource();

            public RuntimeFixture()
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                Assert.That(asset, Is.Not.Null);
                Root = Object.Instantiate(asset, Origin.transform);
                Host = Root.GetComponent<VirtualHandHost>();
                Pair = Root.GetComponent<ControllerHandPair>();
                Router = Root.GetComponent<HandInputRouter>();
                Provider = Router.TrackedSource;
                Provider.SetStreamClock(Clock);

                Pair.enabled = false;
                var serialized = new SerializedObject(Pair);
                serialized.FindProperty("seatedHandSettingsPlayerPrefsKey").stringValue = "";
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Pair.enabled = true;
            }

            public AuthorizedHandInputGrant Authorize(
                AuthorizedHandInputSource source, string sourceId)
            {
                Assert.That(Host.TryAuthorizeSoftwareInput(source, sourceId,
                    out var grant, out var decision), Is.True, decision.Detail);
                return grant;
            }

            public void Submit(AuthorizedHandInputGrant grant,
                               AuthorizedHandInputFrame frame)
            {
                Assert.That(Host.TrySubmitAuthorizedInput(grant, frame,
                    out var decision), Is.True, decision.Refusal + ": " + decision.Detail);
            }

            public void Dispose()
            {
                if (Origin)
                    Object.Destroy(Origin);
            }
        }

        sealed class DeviceSource : ITrackedJointEpochSource
        {
            TrackedJointSample[] _left;
            public bool Running = true;
            public double Timestamp { get; private set; }
            public bool IsRunning => Running;
            public string TrackingOriginId => "h15-device-fixture";
            public string InputSource => "device";
            public long GetSourceEpoch(SeatedHandSide side) => 1;

            public void Emit(double timestamp, SeatedHandSide side)
            {
                Timestamp = timestamp;
                if (side == SeatedHandSide.Left)
                    _left = Make();
            }

            public bool TryGetJoints(SeatedHandSide side,
                                     out TrackedJointSample[] samples)
            {
                if (!Running || side != SeatedHandSide.Left)
                {
                    samples = null;
                    return false;
                }
                samples = _left;
                _left = null;
                return samples != null;
            }

            static TrackedJointSample[] Make()
            {
                var result = new TrackedJointSample[JointLayoutBridge.PublicCount];
                for (int i = 0; i < result.Length; i++)
                {
                    int id = i + 1;
                    bool index = id >= (int)TrackedJoint.IndexMetacarpal &&
                                 id <= (int)TrackedJoint.IndexTip;
                    result[i] = new TrackedJointSample
                    {
                        JointId = id,
                        IsValid = true,
                        Pose = new Pose(new Vector3(-0.15f, 1f + id * 0.01f, 0.4f),
                            index ? Quaternion.Euler(50f, 0f, 0f) : Quaternion.identity)
                    };
                }
                return result;
            }
        }
    }
}
#endif
