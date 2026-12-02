using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H03-021 targeted EditMode tests: the 21-to-26 MediaPipe mapping
    /// with explicit provenance boundaries, declared calibration, and the
    /// ITrackedJointSource seam behavior. Software-only — no MediaPipe
    /// package, camera, or device is involved.
    /// </s    summary>
    public class MediaPipeJointSourceTests
    {
        static Vector3[] Landmarks21()
        {
            // Deterministic non-degenerate landmark set: wrist at origin,
            // fingertips on a grid, metacarpals between.
            var l = new Vector3[21];
            l[0] = new Vector3(0f, 0f, 0f);                 // wrist
            for (int i = 1; i < 21; i++)
                l[i] = new Vector3(
                    -0.05f + (i % 4) * 0.03f,
                    0.02f * (i / 4),
                    -0.02f + i * 0.004f);
            return l;
        }

        static Matrix4x4 Identity => Matrix4x4.identity;

        // ---- mapping contract ---------------------------------------------

        [Test]
        public void MapLandmarks_Produces26Slots_WithMeasuredJointsValid()
        {
            var mapped = MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, 1f);
            Assert.AreEqual(26, mapped.Length);

            // Wrist (id 1) is measured from landmark 0.
            Assert.IsTrue(mapped[0].IsValid);
            Assert.AreEqual(1, mapped[0].JointId);
            Assert.AreEqual(0f, mapped[0].Pose.position.x, 1e-5f);

            // Index MCP (id 8) is measured from landmark 5.
            Assert.IsTrue(mapped[7].IsValid);
            Assert.AreEqual(8, mapped[7].JointId);

            // Thumb tip (id 5) is measured from landmark 4.
            Assert.IsTrue(mapped[4].IsValid);
            Assert.AreEqual(5, mapped[4].JointId);
        }

        [Test]
        public void Palm_IsKinematicInference_FromWristAndMiddleMcp()
        {
            var mapped = MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, 1f);
            // Palm (id 2, slot 1) is the declared inference joint.
            Assert.IsTrue(mapped[1].IsValid);
            Assert.AreEqual(2, mapped[1].JointId);

            Vector3 wrist = mapped[0].Pose.position;
            Vector3 middleMcp = mapped[11].Pose.position;
            Vector3 expected = Vector3.Lerp(wrist, middleMcp, 0.35f);
            Assert.AreEqual(expected.x, mapped[1].Pose.position.x, 1e-5f);
            Assert.AreEqual(expected.y, mapped[1].Pose.position.y, 1e-5f);
        }

        [Test]
        public void ProvenanceMap_NeverClaimsInferenceAsDevice()
        {
            // The declared boundary: landmark 1 (thumb CMC) is an inference
            // anchor; every other landmark is a device estimate.
            Assert.AreEqual(LandmarkProvenance.KinematicInference,
                MediaPipeJointSource.LandmarkProvenanceMap[1]);
            for (int i = 0; i < 21; i++)
            {
                if (i == 1) continue;
                Assert.AreEqual(LandmarkProvenance.DeviceEstimate,
                    MediaPipeJointSource.LandmarkProvenanceMap[i],
                    $"landmark {i} must stay a device estimate");
            }
        }

        [Test]
        public void Scale_AppliesExplicitMetres()
        {
            var l = Landmarks21();
            var identity = MediaPipeJointSource.MapLandmarks(l, Identity, 1f);
            var scaled = MediaPipeJointSource.MapLandmarks(l, Identity, 2f);

            Vector3 a = identity[7].Pose.position;   // index MCP
            Vector3 b = scaled[7].Pose.position;
            Assert.AreEqual(a.x * 2f, b.x, 1e-4f);
            Assert.AreEqual(a.y * 2f, b.y, 1e-4f);
            Assert.AreEqual(a.z * 2f, b.z, 1e-4f);
        }

        [Test]
        public void WrongLandmarkCount_IsRejected()
        {
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(new Vector3[20], Identity, 1f));
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(null, Identity, 1f));
        }

        [Test]
        public void NonPositiveScale_IsRejected()
        {
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, 0f));
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, float.NaN));
        }

        // ---- calibration --------------------------------------------------

        [Test]
        public void Calibrate_AppliesDeclaredRigidTransform()
        {
            var mapped = MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, 1f);
            var rot = Quaternion.Euler(0f, 90f, 0f);
            var offset = new Vector3(1f, 2f, 3f);
            var calibrated = MediaPipeJointSource.Calibrate(mapped, offset, rot);

            // Wrist: rotate (0,0,0) then translate = exactly the offset.
            Assert.AreEqual(offset, calibrated[0].Pose.position);
            // A non-zero point rotates: (1,0,0) rotated 90° about Y → (0,0,-1).
            Vector3 before = mapped[7].Pose.position;
            Vector3 expected = rot * before + offset;
            Assert.AreEqual(expected.x, calibrated[7].Pose.position.x, 1e-4f);
            Assert.AreEqual(expected.z, calibrated[7].Pose.position.z, 1e-4f);
        }

        // ---- ITrackedJointSource seam ---------------------------------------

        [Test]
        public void Source_ServesMappedSamples_ThroughTheSeam()
        {
            Vector3[]? served = Landmarks21();
            double now = 123.5;
            var go = new GameObject("mpCam");
            try
            {
                var source = new MediaPipeJointSource(
                    side => served,
                    go.transform, 1f,
                    clock: () => now,
                    trackingOriginId: "mediapipe-cpu-replay",
                    inputSource: "software-replay");

                Assert.IsTrue(source.IsRunning);
                Assert.AreEqual("mediapipe-cpu-replay", source.TrackingOriginId);
                Assert.AreEqual("software-replay", source.InputSource);

                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out var samples));
                Assert.AreEqual(26, samples.Length);
                Assert.IsTrue(samples[0].IsValid);
                Assert.AreEqual(now, source.Timestamp, 1e-9);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Source_UntrackedHand_ReturnsFalse_WithoutThrowing()
        {
            var go = new GameObject("mpCam2");
            try
            {
                var source = new MediaPipeJointSource(
                    side => null,   // hand not tracked
                    go.transform, 1f,
                    clock: () => 1.0,
                    trackingOriginId: "mediapipe-cpu-replay",
                    inputSource: "software-replay");
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out var samples));
                Assert.AreEqual(0, samples.Length);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Stop_EndsTheStream()
        {
            var go = new GameObject("mpCam3");
            try
            {
                var source = new MediaPipeJointSource(
                    side => Landmarks21(), go.transform, 1f,
                    clock: () => 1.0,
                    trackingOriginId: "o", inputSource: "software-replay");
                source.Stop();
                Assert.IsFalse(source.IsRunning);
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
