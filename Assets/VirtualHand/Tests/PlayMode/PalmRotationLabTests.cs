using System;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// GLM-H10-152: palm-relative rotation lab PlayMode checks. All fixtures
    /// are explicitly synthetic scripted transforms — no device, no production
    /// runtime. Spec metrics: known movement/residual within 0.001 rad,
    /// co-rotation below 0.001 rad.
    /// </summary>
    public class PalmRotationLabTests
    {
        private const float ToleranceRad = 0.001f;

        private GameObject palmRoot;
        private GameObject objectRoot;
        private PalmRotationLab lab;

        [SetUp]
        public void SetUp()
        {
            palmRoot = new GameObject("Palm");
            objectRoot = new GameObject("Object");
            lab = palmRoot.AddComponent<PalmRotationLab>();
            lab.palm = palmRoot.transform;
            lab.objectTransform = objectRoot.transform;
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.Destroy(palmRoot);
            UnityEngine.Object.Destroy(objectRoot);
        }

        // ------------------------------------------------------------------
        // Experiment 1: stationary palm, 90° object rotation about Y
        // ------------------------------------------------------------------

        [Test]
        public void StationaryPalm90DegreeObjectRotation()
        {
            Assert.IsTrue(lab.BeginTrial("stationary-90"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));

            var result = lab.CompleteTrial();
            Assert.AreEqual("completed", result.Status);
            Assert.AreEqual(Mathf.PI / 2f, result.RelativeNetAngleRad.Value, ToleranceRad,
                "90° object rotation must read as 90° relative movement");
        }

        // ------------------------------------------------------------------
        // Experiment 2: palm and object rotate about the same center — no
        // relative movement, and the 90° target must NOT be satisfied
        // ------------------------------------------------------------------

        [Test]
        public void CoRotationYieldsZeroRelativeMotionAndCannotSatisfyTarget()
        {
            lab.targetLocalRotation = Quaternion.Euler(0f, 90f, 0f);
            Assert.IsTrue(lab.BeginTrial("co-rotation"));
            Assert.IsTrue(lab.RecordPose(0f));
            Quaternion halfTurn = Quaternion.Euler(0f, 40f, 0f);
            palmRoot.transform.rotation = halfTurn * palmRoot.transform.rotation;
            objectRoot.transform.rotation = halfTurn * objectRoot.transform.rotation;
            Assert.IsTrue(lab.RecordPose(1f));

            var result = lab.CompleteTrial();
            Assert.AreEqual("completed", result.Status);
            Assert.That(result.RelativeNetAngleRad.Value, Is.LessThanOrEqualTo(ToleranceRad),
                "co-rotation must produce zero relative movement");
            Assert.That(result.ResidualAngleRad.Value, Is.GreaterThanOrEqualTo(Mathf.PI / 4f),
                "co-rotation must not satisfy a 90° target");
        }

        // ------------------------------------------------------------------
        // Experiment 3: cylinder roll about its own axis — the off-axis
        // marker must change while the cylinder axis itself does not
        // ------------------------------------------------------------------

        [Test]
        public void CylinderRollAroundAxisChangesOffAxisMarker()
        {
            Assert.IsTrue(lab.BeginTrial("cylinder-roll"));
            Assert.IsTrue(lab.RecordPose(0f));
            Vector3 markerBefore = lab.MarkerWorldAxis(0);
            objectRoot.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            Assert.IsTrue(lab.RecordPose(1f));
            Vector3 markerAfter = lab.MarkerWorldAxis(1);

            var result = lab.CompleteTrial();
            Assert.AreEqual("completed", result.Status);
            Assert.AreEqual(Mathf.PI / 2f, result.RelativeNetAngleRad.Value, ToleranceRad);

            // X-axis marker rotates away from X under a Z roll — proof of roll
            // even though a cylinder's own axis (Y here) is unchanged.
            Assert.That(Vector3.Angle(markerBefore, markerAfter), Is.GreaterThanOrEqualTo(45f),
                "off-axis marker must move under roll");
            Assert.That(Mathf.Abs(Vector3.Dot(markerBefore.normalized, markerAfter.normalized)),
                Is.LessThanOrEqualTo(0.9f), "marker axis must not stay parallel");
        }

        // ------------------------------------------------------------------
        // Experiment 4: known 180° turn and q / −q sign equivalence
        // ------------------------------------------------------------------

        [Test]
        public void Known180DegreeTurnReadsPi()
        {
            Assert.IsTrue(lab.BeginTrial("180-degrees"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));

            var result = lab.CompleteTrial();
            Assert.AreEqual(Mathf.PI, result.RelativeNetAngleRad.Value, ToleranceRad);
        }

        [Test]
        public void SignEquivalentQuaternionsGiveSameAngle()
        {
            Quaternion q = Quaternion.Euler(0f, 90f, 0f);
            Quaternion minusQ = new Quaternion(-q.x, -q.y, -q.z, -q.w);

            Assert.AreEqual(0f, PalmRotationLab.GeodesicAngleRad(q, minusQ), ToleranceRad,
                "q and −q are the same rotation");

            // 90° turn from identity must read the same from both signs
            float a = PalmRotationLab.GeodesicAngleRad(Quaternion.identity, q);
            float b = PalmRotationLab.GeodesicAngleRad(Quaternion.identity, minusQ);
            Assert.AreEqual(a, b, ToleranceRad);
            Assert.AreEqual(Mathf.PI / 2f, a, ToleranceRad);
        }

        // ------------------------------------------------------------------
        // Experiment 5: deliberate wrong signed-axis target + invalid case
        // ------------------------------------------------------------------

        [Test]
        public void WrongSignedAxisTargetCannotBeSatisfied()
        {
            // object ends at +90° about Y; target is −90° about Y
            lab.targetLocalRotation = Quaternion.Euler(0f, -90f, 0f);
            Assert.IsTrue(lab.BeginTrial("wrong-signed-axis"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));

            var result = lab.CompleteTrial();
            Assert.AreEqual("completed", result.Status);
            Assert.That(result.ResidualAngleRad.Value, Is.GreaterThanOrEqualTo(Mathf.PI / 2f),
                "a wrong signed-axis target must not report success");
        }

        [Test]
        public void InvalidSampleRejectsTheTrial()
        {
            // Unity's Transform.rotation setter refuses a zero quaternion, so
            // the invalid branch is exercised through the public pure gate
            // (the same gate RecordPose applies to every real readback).
            Assert.IsFalse(PalmRotationLab.IsValidSample(
                Vector3.zero, Quaternion.identity, Vector3.zero,
                new Quaternion(0f, 0f, 0f, 0f)), "near-zero quaternion must fail the gate");
            Assert.IsFalse(PalmRotationLab.IsValidSample(
                new Vector3(float.NaN, 0f, 0f), Quaternion.identity,
                Vector3.zero, Quaternion.identity), "NaN position must fail the gate");
            Assert.IsTrue(PalmRotationLab.IsValidSample(
                Vector3.zero, Quaternion.identity, Vector3.zero, Quaternion.identity),
                "finite identity poses must pass the gate");

            // End to end: CompleteTrial still reports a rejected trace with
            // null scalars when RecordPose flags a sample invalid (missing ref).
            lab.palm = null;
            Assert.IsTrue(lab.BeginTrial("invalid-quaternion"));
            Assert.IsFalse(lab.RecordPose(0f));
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
            Assert.IsNull(result.RelativeNetAngleRad);
            Assert.IsNull(result.ResidualAngleRad);
            StringAssert.Contains("invalid_sample", result.RejectionReason);
        }

        // ------------------------------------------------------------------
        // Edge cases: reset mid-trial, non-monotonic time, missing reference
        // ------------------------------------------------------------------

        [Test]
        public void ResetMidTrialDiscardsPreviousSamples()
        {
            Assert.IsTrue(lab.BeginTrial("reset-mid-trial"));
            Assert.IsTrue(lab.RecordPose(0f));
            lab.ResetTrial();
            Assert.IsFalse(lab.TrialActive);

            Assert.IsTrue(lab.BeginTrial("reset-mid-trial-2"));
            Assert.AreEqual(0, lab.Samples.Count);
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status, "empty restarted trial must reject");
        }

        [Test]
        public void BackwardTimeIsFlaggedInvalid()
        {
            Assert.IsTrue(lab.BeginTrial("backward-time"));
            Assert.IsTrue(lab.RecordPose(2f));
            Assert.IsFalse(lab.RecordPose(1f), "backwards time must be flagged invalid");
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
        }

        [Test]
        public void MissingPalmReferenceRejectsTrial()
        {
            lab.palm = null;
            Assert.IsTrue(lab.BeginTrial("missing-palm"));
            Assert.IsFalse(lab.RecordPose(0f));
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
        }

        // ------------------------------------------------------------------
        // Integration: actual Transform readback — changed target/object pose
        // changes the scored residual.
        // ------------------------------------------------------------------

        [Test]
        public void ChangedTargetOrPoseChangesResidualReadback()
        {
            lab.targetLocalRotation = Quaternion.Euler(0f, 90f, 0f);

            Assert.IsTrue(lab.BeginTrial("integration-hit"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));
            float residualHit = lab.CompleteTrial().ResidualAngleRad.Value;

            lab.ResetTrial();
            Assert.IsTrue(lab.BeginTrial("integration-miss"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.rotation = Quaternion.Euler(0f, 23f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));
            float residualMiss = lab.CompleteTrial().ResidualAngleRad.Value;

            Assert.That(residualHit, Is.LessThanOrEqualTo(ToleranceRad), "aligned pose must satisfy the target");
            Assert.That(residualMiss, Is.GreaterThan(0.1f), "different pose must change the residual");
        }

        // ------------------------------------------------------------------
        // Trace contract
        // ------------------------------------------------------------------

        [Test]
        public void ExportTraceCarriesContractSchemaAndResult()
        {
            lab.targetLocalRotation = Quaternion.Euler(0f, 90f, 0f);
            Assert.IsTrue(lab.BeginTrial("trace-contract"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));
            lab.CompleteTrial();

            string json = lab.ExportTraceJson();
            StringAssert.Contains("\"schema\": \"inhand-palm-motion/v1\"", json);
            StringAssert.Contains("\"case_id\": \"trace-contract\"", json);
            StringAssert.Contains("\"fixture_kind\": \"synthetic\"", json);
            StringAssert.Contains("\"status\": \"completed\"", json);
            StringAssert.Contains("\"residual_angle_rad\":", json);
        }

        [Test]
        public void ExportTraceWritesFileOnDisk()
        {
            Assert.IsTrue(lab.BeginTrial("trace-file"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));
            lab.CompleteTrial();

            string path = System.IO.Path.Combine(Application.temporaryCachePath, "palm-rotation-trace.json");
            lab.ExportTrace(path);
            StringAssert.Contains("inhand-palm-motion/v1", System.IO.File.ReadAllText(path));
        }
    }
}
