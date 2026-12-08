using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H03-011: package-free injectable 26-joint source seam tests.
    /// Official XR Hands semantics: Wrist=1, Palm=2, ..., LittleTip=26;
    /// Invalid=0 and EndMarker=27 are sentinels and must be rejected, along
    /// with negative and out-of-range values. No XR package installed; all
    /// inputs are synthetic fake sources except for the attachment contract,
    /// which verifies wiring only. A native runtime/device run remains
    /// UNVERIFIED.
    /// </summary>
    public class TrackedJointSourceTests
    {
        private static TrackedJointSample J(int officialId, bool valid = true)
        {
            return new TrackedJointSample
            {
                JointId = officialId,
                Pose = new Pose(new Vector3(0.01f * officialId, 0, 0), Quaternion.identity),
                IsValid = valid,
            };
        }

        /// <summary>Fake source returning a full 26-joint frame for both hands.</summary>
        private sealed class FakeFullSource : ITrackedJointSource
        {
            public double Timestamp { get; set; } = 10.0;
            public bool IsRunning { get; set; } = true;
            public string TrackingOriginId => "fake-origin";
            public string InputSource => "synthetic-fake";
            public bool LeftAvailable = true;
            public bool RightAvailable = true;
            public float PositionOffset;
            public int Calls;
            readonly TrackedJointSample[] _leftSamples =
                new TrackedJointSample[TrackedJointSourceSeam.JointCount];
            readonly TrackedJointSample[] _rightSamples =
                new TrackedJointSample[TrackedJointSourceSeam.JointCount];

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                Calls++;
                if ((side == SeatedHandSide.Left && !LeftAvailable)
                    || (side == SeatedHandSide.Right && !RightAvailable))
                {
                    samples = null;
                    return false;
                }
                samples = side == SeatedHandSide.Left ? _leftSamples : _rightSamples;
                for (int id = 1; id <= 26; id++)
                {
                    var sample = J(id);
                    sample.Pose.position += Vector3.right * PositionOffset;
                    samples[id - 1] = sample;
                }
                return true;
            }
        }

        private sealed class PerSideTimestampSource : ITrackedJointPerSideTimestampSource
        {
            public double Timestamp => Math.Max(LeftTimestamp, RightTimestamp);
            public double LeftTimestamp = 12.0d;
            public double RightTimestamp = 27.0d;
            public bool IsRunning => true;
            public string TrackingOriginId => "per-side-origin";
            public string InputSource => "synthetic-per-side-clock";
            readonly TrackedJointSample[] _left = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
            readonly TrackedJointSample[] _right = new TrackedJointSample[TrackedJointSourceSeam.JointCount];

            public double GetSourceTimestamp(SeatedHandSide side) =>
                side == SeatedHandSide.Left ? LeftTimestamp :
                side == SeatedHandSide.Right ? RightTimestamp : -1d;

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = side == SeatedHandSide.Left ? _left :
                    side == SeatedHandSide.Right ? _right : null;
                if (samples == null)
                    return false;
                for (int id = 1; id <= TrackedJointSourceSeam.JointCount; id++)
                    samples[id - 1] = J(id);
                return true;
            }
        }

        /// <summary>Source that stopped running (e.g. subsystem shut down).</summary>
        private sealed class StoppedSource : ITrackedJointSource
        {
            public double Timestamp => 5.0;
            public bool IsRunning => false;
            public string TrackingOriginId => "stopped-origin";
            public string InputSource => "synthetic-stopped";
            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = null;
                return false;
            }
        }

        private static TrackedJointSample[] Full26(
            int skipId = -1,
            bool skipValid = false,
            int overrideId = -1)
        {
            var list = new List<TrackedJointSample>();
            for (int id = 1; id <= 26; id++)
            {
                if (id == skipId && skipValid) continue;
                int useId = id;
                if (id == skipId && !skipValid) useId = overrideId;
                list.Add(J(useId));
            }
            return list.ToArray();
        }

        // ---------- Explicit ID conversion ----------

        [Test]
        public void WristIs1_PalmIs2_ExplicitConversion()
        {
            Assert.That(TrackedJointSourceSeam.TryGetJointIndex(1, out int wristIdx));
            Assert.AreEqual(0, wristIdx);
            Assert.That(TrackedJointSourceSeam.TryGetJointIndex(2, out int palmIdx));
            Assert.AreEqual(1, palmIdx);
        }

        [Test]
        public void All26Ids_Accepted_ZeroBased()
        {
            for (int id = 1; id <= 26; id++)
            {
                Assert.That(TrackedJointSourceSeam.TryGetJointIndex(id, out int idx),
                    $"id {id} must be accepted");
                Assert.AreEqual(id - 1, idx);
            }
        }

        [Test]
        public void Sentinels_AndOutOfRange_AreRejected()
        {
            Assert.IsFalse(TrackedJointSourceSeam.TryGetJointIndex(0, out _), "Invalid=0 rejected");
            Assert.IsFalse(TrackedJointSourceSeam.TryGetJointIndex(27, out _), "EndMarker=27 rejected");
            Assert.IsFalse(TrackedJointSourceSeam.TryGetJointIndex(-1, out _), "negative rejected");
            Assert.IsFalse(TrackedJointSourceSeam.TryGetJointIndex(int.MinValue, out _), "min rejected");
            Assert.IsFalse(TrackedJointSourceSeam.TryGetJointIndex(int.MaxValue, out _), "max rejected");
            Assert.IsFalse(TrackedJointSourceSeam.TryGetJointIndex(100, out _), "far out-of-range rejected");
        }

        // ---------- Frame assembly ----------

        [Test]
        public void Full26Frame_Assembled_BothHandsIndependent()
        {
            var fake = new FakeFullSource();
            var providerGo = new GameObject("provider");
            try
            {
                var provider = providerGo.AddComponent<XRHandsPoseProvider>();
                provider.SetSource(fake);
                Assert.That(provider.UpdateFromSource());

                var left = provider.GetFrame(SeatedHandSide.Left);
                var right = provider.GetFrame(SeatedHandSide.Right);

                Assert.AreEqual(26, left.jointPoses.Length, "26/26 IDs accepted (left)");
                Assert.AreEqual(26, right.jointPoses.Length, "26/26 IDs accepted (right)");
                for (int i = 0; i < 26; i++)
                {
                    Assert.IsTrue(left.jointValidity[i], $"left joint {i + 1} valid");
                    Assert.IsTrue(right.jointValidity[i], $"right joint {i + 1} valid");
                }
                // Left/right independence: distinct side labels, no shared array.
                Assert.AreEqual(SeatedHandSide.Left, left.side);
                Assert.AreEqual(SeatedHandSide.Right, right.side);
                Assert.AreNotSame(left.jointPoses, right.jointPoses);
                Assert.AreEqual(2, fake.Calls, "one call per hand");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(providerGo);
            }
        }

        [Test]
        public void Provider_UsesIndependentPerSideSourceTimestamps()
        {
            var source = new PerSideTimestampSource();
            var providerGo = new GameObject("provider");
            try
            {
                var provider = providerGo.AddComponent<XRHandsPoseProvider>();
                provider.SetSource(source);

                Assert.That(provider.UpdateFromSource(), Is.True);
                Assert.AreEqual(12.0d, provider.GetFrame(SeatedHandSide.Left).timestamp,
                    "a newer right-hand callback must not relabel the left-hand frame");
                Assert.AreEqual(27.0d, provider.GetFrame(SeatedHandSide.Right).timestamp);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(providerGo);
            }
        }

        [Test]
        public void Host_AttachesNativeSourceToExistingProviderAndDetachesByIdentity()
        {
            var origin = new GameObject("Tracking Origin");
            var hostObject = new GameObject("Neuralife Host");
            hostObject.transform.SetParent(origin.transform, false);
            try
            {
                var pair = hostObject.AddComponent<ControllerHandPair>();
                pair.trackingOrigin = origin.transform;
                var provider = hostObject.AddComponent<XRHandsPoseProvider>();
                var router = hostObject.AddComponent<HandInputRouter>();
                router.ConfigureControllerSource(pair, provider);
                pair.inputRouter = router;
                var host = hostObject.AddComponent<VirtualHandHost>();

                XRHandsTrackedJointSource source = host.AttachXRHandsTracking();
                Assert.AreSame(source, host.AttachXRHandsTracking(),
                    "XR Hands attachment is idempotent for its existing source");
                Assert.AreSame(source, host.AttachedTrackedSource,
                    "the Host attaches the native source through its existing provider");
                Assert.AreSame(provider, router.TrackedSource);
                Assert.AreEqual(1, hostObject.GetComponents<XRHandsPoseProvider>().Length,
                    "optical tracking reuses the sole provider");
                Assert.AreEqual(1, hostObject.GetComponents<XRHandsTrackedJointSource>().Length,
                    "repeated setup does not add another native sampler");
                Assert.AreEqual("Tracking Origin", source.TrackingOriginId);

                Assert.That(host.DetachXRHandsTracking(), Is.True,
                    "the Host can release the exact source it attached");
                Assert.IsNull(host.AttachedTrackedSource);
                Assert.AreSame(provider, router.TrackedSource,
                    "detaching leaves the existing route objects in place");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostObject);
                UnityEngine.Object.DestroyImmediate(origin);
            }
        }

        [Test]
        public void Provider_AcceptedFrameCarriesUnityReceiptTimestamp()
        {
            var fake = new FakeFullSource();
            var providerGo = new GameObject("provider");
            try
            {
                var provider = providerGo.AddComponent<XRHandsPoseProvider>();
                provider.SetSource(fake);
                double beforePollRealtimeS = Time.realtimeSinceStartupAsDouble;

                Assert.That(provider.PollFromSource(), Is.True);

                double afterPollRealtimeS = Time.realtimeSinceStartupAsDouble;
                Assert.That(provider.TryGetAcceptedFrame(SeatedHandSide.Left,
                    out _, out _, out _, out double acceptedObservedRealtimeS), Is.True);
                Assert.That(acceptedObservedRealtimeS,
                    Is.InRange(beforePollRealtimeS, afterPollRealtimeS),
                    "tracked acceptance time must use this Unity process clock");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(providerGo);
            }
        }

        [Test]
        public void Provider_GetFrameKeepsSnapshotAcrossLaterPolls()
        {
            var fake = new FakeFullSource();
            var providerGo = new GameObject("provider");
            try
            {
                var provider = providerGo.AddComponent<XRHandsPoseProvider>();
                provider.SetSource(fake);
                Assert.That(provider.UpdateFromSource());
                var before = provider.GetFrame(SeatedHandSide.Left);
                Vector3 beforePosition = before.jointPoses[0].position;
                var beforeTypedSample = before.declaredTypedPayload[0];

                fake.Timestamp += 1.0;
                fake.PositionOffset = 1f;
                Assert.That(provider.UpdateFromSource());
                var after = provider.GetFrame(SeatedHandSide.Left);

                Assert.AreNotSame(before.jointPoses, after.jointPoses,
                    "public frame reads own arrays so a retained snapshot is stable");
                Assert.AreNotSame(before.declaredTypedPayload, after.declaredTypedPayload,
                    "public typed payloads are also independent snapshots");
                Assert.AreEqual(beforePosition, before.jointPoses[0].position,
                    "a later poll must not mutate an earlier public snapshot");
                Assert.AreEqual(beforePosition, beforeTypedSample.Value.position,
                    "a retained immutable typed sample stays on its original frame");
                Assert.AreNotEqual(beforePosition, after.jointPoses[0].position,
                    "the next public snapshot reflects the newer source frame");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(providerGo);
            }
        }

        [Test]
        public void RejectedDuplicateTimestamp_DoesNotMutateAcceptedFrameSnapshot()
        {
            var fake = new FakeFullSource();
            var providerGo = new GameObject("provider");
            try
            {
                var provider = providerGo.AddComponent<XRHandsPoseProvider>();
                provider.SetSource(fake);
                Assert.That(provider.PollFromSource(), Is.True);

                Assert.That(provider.TryGetAcceptedFrame(SeatedHandSide.Left,
                    out var acceptedBefore, out _, out _), Is.True);
                Vector3 acceptedWristBefore = acceptedBefore.jointPoses[0].position;

                // The source reports another sample with the same timestamp.
                // It must be rejected, even though it reuses the same input
                // arrays with different data.
                fake.PositionOffset = 2f;
                Assert.That(provider.PollFromSource(), Is.False);

                Assert.That(provider.TryGetAcceptedFrame(SeatedHandSide.Left,
                    out var acceptedAfter, out _, out _), Is.True,
                    "the prior accepted segment remains readable");
                Assert.AreEqual(acceptedWristBefore, acceptedAfter.jointPoses[0].position,
                    "a rejected poll must not overwrite the pose tied to the accepted revision");
                Assert.AreNotEqual(acceptedWristBefore,
                    provider.GetFrame(SeatedHandSide.Left).jointPoses[0].position,
                    "the latest raw poll buffer may show the rejected sample independently");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(providerGo);
            }
        }

        [Test]
        public void BuildFrameInto_ReusesBuffers_WhileBuildFrameReturnsFreshSnapshot()
        {
            var samples = Full26();
            var reusable = default(HandTrackingFrame);
            TrackedJointSourceSeam.BuildFrameInto(
                ref reusable, SeatedHandSide.Left, samples, 1.0, "origin", "device");
            Pose[] poses = reusable.jointPoses;
            bool[] validity = reusable.jointValidity;
            PublicJointSample[] typed = reusable.declaredTypedPayload;
            PublicJointSample retainedSample = typed[0];

            samples[4] = J(5, valid: false);
            TrackedJointSourceSeam.BuildFrameInto(
                ref reusable, SeatedHandSide.Left, samples, 2.0, "origin", "device");

            Assert.AreSame(poses, reusable.jointPoses);
            Assert.AreSame(validity, reusable.jointValidity);
            Assert.AreSame(typed, reusable.declaredTypedPayload);
            Assert.AreNotSame(retainedSample, typed[0],
                "reused buffers replace immutable samples instead of mutating retained objects");
            Assert.IsFalse(reusable.jointValidity[4], "cleared validity reflects the new frame");
            Assert.IsTrue(reusable.jointValidity[3]);

            samples[4] = J(0);
            TrackedJointSourceSeam.BuildFrameInto(
                ref reusable, SeatedHandSide.Left, samples, 2.5, "origin", "device");
            Assert.IsNull(reusable.declaredTypedPayload[4],
                "an invalid ID must not leave the previous frame's typed sample behind");
            Assert.IsFalse(reusable.jointValidity[4]);

            var snapshot = TrackedJointSourceSeam.BuildFrame(
                SeatedHandSide.Left, samples, 3.0, "origin", "device");
            Assert.AreNotSame(poses, snapshot.jointPoses,
                "the convenience builder still returns independent snapshot arrays");
        }

        [Test]
        public void WristPose_PromotedToFrameWrist()
        {
            var samples = new TrackedJointSample[26];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = J(id);
            samples[0] = new TrackedJointSample
            {
                JointId = 1, // Wrist
                Pose = new Pose(new Vector3(1, 2, 3), Quaternion.Euler(10, 20, 30)),
                IsValid = true,
            };
            var frame = TrackedJointSourceSeam.BuildFrame(SeatedHandSide.Left, samples, 1.0, "origin", "device");
            Assert.AreEqual(new Vector3(1, 2, 3), frame.wristPosition);
            Assert.AreEqual(Quaternion.Euler(10, 20, 30), frame.wristRotation);
            Assert.IsTrue(frame.wristPositionValid);
            Assert.IsTrue(frame.wristRotationValid);
        }

        [Test]
        public void MissingJoint_IsMarkedInvalid_OthersUnaffected()
        {
            var frame = TrackedJointSourceSeam.BuildFrame(
                SeatedHandSide.Right, Full26(skipId: 5, skipValid: true), 1.0, "origin", "device");
            Assert.IsFalse(frame.jointValidity[4], "joint id 5 (index 4) missing -> invalid");
            Assert.IsTrue(frame.jointValidity[3], "joint id 4 stays valid");
            Assert.IsTrue(frame.jointValidity[5], "joint id 6 stays valid");
        }

        [Test]
        public void InvalidIds_AreDropped_FromFrameAssembly()
        {
            var samples = new List<TrackedJointSample>();
            for (int id = 1; id <= 26; id++) samples.Add(J(id));
            samples.Add(J(0));   // Invalid sentinel
            samples.Add(J(27));  // EndMarker sentinel
            samples.Add(J(-3));  // negative
            samples.Add(J(99));  // out-of-range

            var frame = TrackedJointSourceSeam.BuildFrame(
                SeatedHandSide.Left, samples.ToArray(), 1.0, "origin", "device");

            int valid = 0;
            foreach (var v in frame.jointValidity) if (v) valid++;
            Assert.AreEqual(26, valid, "sentinels/out-of-range never become joints");
        }

        // ---------- Provider lifecycle ----------

        [Test]
        public void Provider_WithoutSource_ReturnsFalseAndStaysInert()
        {
            var go = new GameObject("provider");
            try
            {
                var provider = go.AddComponent<XRHandsPoseProvider>();
                Assert.IsFalse(provider.UpdateFromSource());
                Assert.IsNull(provider.GetFrame(SeatedHandSide.Left).jointPoses == null
                    ? null
                    : provider.GetFrame(SeatedHandSide.Left).jointPoses);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SourceStop_ReturnsFalse_FrameStale()
        {
            var go = new GameObject("provider");
            try
            {
                var provider = go.AddComponent<XRHandsPoseProvider>();
                var fake = new FakeFullSource();
                provider.SetSource(fake);
                Assert.That(provider.UpdateFromSource());
                var before = provider.GetFrame(SeatedHandSide.Left);

                provider.SetSource(new StoppedSource());
                Assert.IsFalse(provider.UpdateFromSource(), "stopped source: no update");
                var after = provider.GetFrame(SeatedHandSide.Left);
                Assert.AreEqual(before.timestamp, after.timestamp, "stale frame preserved");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PartialValidity_ThenRecovery_IsReflected()
        {
            var go = new GameObject("provider");
            try
            {
                var provider = go.AddComponent<XRHandsPoseProvider>();
                var fake = new FakeFullSource();
                provider.SetSource(fake);
                Assert.That(provider.UpdateFromSource());
                Assert.IsTrue(provider.GetFrame(SeatedHandSide.Left).jointValidity[10]);

                // Simulate partial invalidity: rebuild a frame where id 11 is invalid.
                var samples = Full26();
                samples[10] = new TrackedJointSample { JointId = 11, Pose = samples[10].Pose, IsValid = false };
                var degraded = TrackedJointSourceSeam.BuildFrame(SeatedHandSide.Left, samples, 2.0, "origin", "device");
                Assert.IsFalse(degraded.jointValidity[10]);
                Assert.IsTrue(degraded.jointValidity[9]);

                // Recovery: full frame again.
                Assert.That(provider.UpdateFromSource());
                Assert.IsTrue(provider.GetFrame(SeatedHandSide.Left).jointValidity[10]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PublicFrameFields_Unchanged_ByContract()
        {
            // Frozen-contract spot check (fields must still exist with same meaning).
            var f = new HandTrackingFrame();
            Assert.AreEqual(0.0, f.timestamp);
            Assert.AreEqual(0, (int)f.side);
            Assert.IsNull(f.jointPoses);
            Assert.IsNull(f.jointValidity);
            Assert.IsFalse(f.isMirrored);
        }

        // ---------- Rework: per-hand success is authoritative; provenance is source-declared ----------

        /// <summary>
        /// Hostile source that violates its contract on the right hand:
        /// returns false while outputting non-null stale samples. The provider
        /// must treat the per-hand boolean as authoritative and not ingest
        /// the stale data.
        /// </summary>
        private sealed class StaleRightOnFalseSource : ITrackedJointSource
        {
            public double Timestamp => 20.0;
            public bool IsRunning => true;
            public string TrackingOriginId => "fake-origin";
            public string InputSource => "synthetic-fake";

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
                for (int id = 1; id <= 26; id++)
                    samples[id - 1] = J(id);
                return side != SeatedHandSide.Right; // false on right, samples stay non-null
            }
        }

        [Test]
        public void PerHandFalse_NonNullStaleSamples_AreNotIngested()
        {
            var go = new GameObject("provider");
            try
            {
                var provider = go.AddComponent<XRHandsPoseProvider>();
                provider.SetSource(new FakeFullSource());
                Assert.That(provider.UpdateFromSource());
                Assert.AreEqual(10.0, provider.GetFrame(SeatedHandSide.Right).timestamp,
                    "precondition: right frame from first source");

                provider.SetSource(new StaleRightOnFalseSource());
                Assert.That(provider.UpdateFromSource(), "left hand updated normally");
                var leftNew = provider.GetFrame(SeatedHandSide.Left);
                var rightNew = provider.GetFrame(SeatedHandSide.Right);

                Assert.AreEqual(20.0, leftNew.timestamp, "left frame refreshed from source");
                Assert.AreEqual(10.0, rightNew.timestamp,
                    "right hand false: stale non-null samples must not be ingested");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void FramesCarrySourceDeclaredProvenance_NotHardcoded()
        {
            var go = new GameObject("provider");
            try
            {
                var provider = go.AddComponent<XRHandsPoseProvider>();
                provider.SetSource(new FakeFullSource());
                Assert.That(provider.UpdateFromSource());

                var left = provider.GetFrame(SeatedHandSide.Left);
                var right = provider.GetFrame(SeatedHandSide.Right);
                Assert.AreEqual("fake-origin", left.trackingOriginId,
                    "trackingOriginId comes from the source declaration");
                Assert.AreEqual("synthetic-fake", left.inputSource,
                    "inputSource comes from the source declaration");
                Assert.AreEqual("fake-origin", right.trackingOriginId, "right hand same origin");
                Assert.AreEqual("synthetic-fake", right.inputSource, "right hand same source label");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ---------- Provider remains dormant until it receives a live source ----------

        [Test]
        public void ProviderNameAndCategory_WithoutAnAttachedSubsystem_AreUnchanged()
        {
            var go = new GameObject("provider");
            try
            {
                var provider = go.AddComponent<XRHandsPoseProvider>();
                Assert.AreEqual("XR Hands", provider.ProviderName);
                Assert.AreEqual("device", provider.SourceCategory);
                Assert.IsFalse(provider.IsActive, "without an attached source the provider stays inactive");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
