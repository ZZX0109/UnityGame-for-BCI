using System;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// GLM-H10-151: palm-relative translation lab PlayMode checks. All fixtures
    /// are explicitly synthetic scripted transforms — no device, no production
    /// runtime. Asserts target the 0.1 mm synthetic-case tolerance.
    /// </summary>
    public class PalmTranslationLabTests
    {
        private const float ToleranceM = 0.0001f; // 0.1 mm

        private GameObject palmRoot;
        private GameObject objectRoot;
        private PalmTranslationLab lab;

        [SetUp]
        public void SetUp()
        {
            palmRoot = new GameObject("Palm");
            objectRoot = new GameObject("Object");
            lab = palmRoot.AddComponent<PalmTranslationLab>();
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
        // Experiment 1: palm stationary, 40 mm straight object motion
        // ------------------------------------------------------------------

        [Test]
        public void StationaryPalm40mmObjectMotionYields40mmDisplacement()
        {
            objectRoot.transform.position = new Vector3(0.02f, 0f, 0f);
            Assert.IsTrue(lab.BeginTrial("palm-stationary-40mm"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.position = new Vector3(-0.02f, 0f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));

            var result = lab.CompleteTrial();
            Assert.AreEqual("completed", result.Status);
            Assert.AreEqual(0.04f, result.RelativeDisplacementM.Value, ToleranceM,
                "straight 40 mm object motion must measure 40 mm");
            Assert.AreEqual(0.04f, result.RelativePathLengthM.Value, ToleranceM);
        }

        // ------------------------------------------------------------------
        // Experiment 2: co-motion — palm and object both move 40 mm,
        // expected relative motion is zero
        // ------------------------------------------------------------------

        [Test]
        public void CoMovingPalmAndObjectYieldZeroRelativeMotion()
        {
            objectRoot.transform.position = new Vector3(0.01f, 0.02f, 0f);
            Assert.IsTrue(lab.BeginTrial("co-move-40mm"));
            Assert.IsTrue(lab.RecordPose(0f));
            palmRoot.transform.position += new Vector3(0.04f, 0f, 0f);
            objectRoot.transform.position += new Vector3(0.04f, 0f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));

            var result = lab.CompleteTrial();
            Assert.AreEqual("completed", result.Status);
            Assert.That(result.RelativeDisplacementM.Value, Is.LessThanOrEqualTo(ToleranceM),
                "co-moving object must not create relative displacement");
            Assert.That(result.RelativePathLengthM.Value, Is.LessThanOrEqualTo(ToleranceM),
                "co-moving object must not create relative path");
        }

        // ------------------------------------------------------------------
        // Experiment 3: palm translates AND rotates while the object keeps a
        // constant palm-local position — relative motion stays zero
        // ------------------------------------------------------------------

        [Test]
        public void PalmMoveAndRotateWithConstantLocalObjectYieldsZeroRelativeMotion()
        {
            objectRoot.transform.position = new Vector3(0f, 0.03f, 0.01f);
            Assert.IsTrue(lab.BeginTrial("palm-move-rotate"));
            Assert.IsTrue(lab.RecordPose(0f));

            palmRoot.transform.position += new Vector3(0.12f, -0.05f, 0.07f);
            palmRoot.transform.rotation = Quaternion.Euler(30f, 45f, 110f) * palmRoot.transform.rotation;
            // keep the object rigidly attached to the palm
            objectRoot.transform.position =
                palmRoot.transform.position + palmRoot.transform.rotation * new Vector3(0f, 0.03f, 0.01f);
            objectRoot.transform.rotation =
                palmRoot.transform.rotation * Quaternion.Euler(0f, 0f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));

            var result = lab.CompleteTrial();
            Assert.AreEqual("completed", result.Status);
            Assert.That(result.RelativeDisplacementM.Value, Is.LessThanOrEqualTo(ToleranceM),
                "rigid attachment must produce zero relative translation");
            Assert.That(result.RelativeNetAngleRad.Value, Is.LessThanOrEqualTo(ToleranceM),
                "rigid attachment must produce zero relative rotation");
        }

        // ------------------------------------------------------------------
        // Experiment 4: move the object out and back — endpoint returns to
        // start within tolerance while path length is preserved (40 mm out)
        // ------------------------------------------------------------------

        [Test]
        public void OutAndBackTrialPreservesPathLengthAndReturnsToStart()
        {
            objectRoot.transform.position = new Vector3(0f, 0f, 0f);
            Assert.IsTrue(lab.BeginTrial("out-and-back-40mm"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.position = new Vector3(0.04f, 0f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));
            objectRoot.transform.position = new Vector3(0f, 0f, 0f);
            Assert.IsTrue(lab.RecordPose(2f));

            var result = lab.CompleteTrial();
            Assert.AreEqual("completed", result.Status);
            Assert.AreEqual(0f, result.RelativeDisplacementM.Value, ToleranceM,
                "return trial must end where it started");
            Assert.AreEqual(0.08f, result.RelativePathLengthM.Value, ToleranceM,
                "out 40 mm + back 40 mm must preserve 80 mm path length");
        }

        // ------------------------------------------------------------------
        // Experiment 5: invalid / duplicate-time samples and mid-trial reset
        // ------------------------------------------------------------------

        [Test]
        public void DuplicateAndBackwardTimesRejectTheTrial()
        {
            Assert.IsTrue(lab.BeginTrial("duplicate-time"));
            Assert.IsTrue(lab.RecordPose(1f));
            Assert.IsFalse(lab.RecordPose(1f), "duplicate time must be flagged invalid");
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
            Assert.IsNull(result.RelativeDisplacementM, "rejected trial must have null scalars");
            Assert.IsNull(result.RelativePathLengthM, "rejected trial must have null scalars");
            Assert.IsNull(result.RelativeNetAngleRad, "rejected trial must have null scalars");
        }

        [Test]
        public void NonFiniteSampleRejectsTheTrial()
        {
            // Unity's Transform.position setter refuses NaN, so the non-finite
            // branch is exercised through the public pure gate (the same gate
            // RecordPose applies to every real readback).
            Assert.IsFalse(PalmTranslationLab.IsValidSample(
                new Vector3(float.NaN, 0f, 0f), Quaternion.identity,
                Vector3.zero, Quaternion.identity), "NaN palm position must fail the gate");
            Assert.IsFalse(PalmTranslationLab.IsValidSample(
                Vector3.zero, Quaternion.identity,
                new Vector3(float.PositiveInfinity, 0f, 0f), Quaternion.identity),
                "infinite object position must fail the gate");
            Assert.IsFalse(PalmTranslationLab.IsValidSample(
                Vector3.zero, new Quaternion(0f, 0f, 0f, 0f),
                Vector3.zero, Quaternion.identity), "degenerate quaternion must fail the gate");
            Assert.IsTrue(PalmTranslationLab.IsValidSample(
                Vector3.zero, Quaternion.identity, Vector3.zero, Quaternion.identity),
                "finite identity poses must pass the gate");

            // End to end: CompleteTrial still reports a rejected trace with
            // null scalars when RecordPose flags a sample invalid (missing ref).
            lab.objectTransform = null;
            Assert.IsTrue(lab.BeginTrial("non-finite"));
            Assert.IsFalse(lab.RecordPose(0f));
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
        }

        [Test]
        public void ResetMidTrialDiscardsPreviousSamples()
        {
            Assert.IsTrue(lab.BeginTrial("reset-mid-trial"));
            Assert.IsTrue(lab.RecordPose(0f));
            lab.ResetTrial();
            Assert.IsFalse(lab.TrialActive, "reset must deactivate the trial");

            Assert.IsTrue(lab.BeginTrial("reset-mid-trial-2"));
            Assert.AreEqual(0, lab.Samples.Count, "reset must discard previous samples");
            Assert.IsTrue(lab.RecordPose(0f));
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status, "one sample is not a valid trial");
        }

        [Test]
        public void BeginTrialWithEmptyCaseIdIsRejected()
        {
            Assert.IsFalse(lab.BeginTrial(null));
            Assert.IsFalse(lab.BeginTrial(""));
            Assert.IsFalse(lab.TrialActive);
        }

        // ------------------------------------------------------------------
        // Integration: actual Transform readback through the lab component;
        // a different configured target changes the view but not the result.
        // ------------------------------------------------------------------

        [Test]
        public void MovementTargetChangesViewButNeverTheObservation()
        {
            objectRoot.transform.position = new Vector3(0.02f, 0f, 0f);
            lab.targetMarker = new GameObject("Marker").transform;
            try
            {
                Assert.IsTrue(lab.BeginTrial("view-vs-observation"));
                lab.movementTarget = new Vector3(9.99f, 0f, 0f);
                lab.ApplyMovementTargetForView();
                Assert.AreEqual(new Vector3(9.99f, 0f, 0f), lab.targetMarker.position,
                    "marker must move to the configured target for the live view");
                Assert.IsTrue(lab.RecordPose(0f));
                objectRoot.transform.position = new Vector3(-0.02f, 0f, 0f);
                Assert.IsTrue(lab.RecordPose(1f));

                var result = lab.CompleteTrial();
                Assert.AreEqual("completed", result.Status);
                Assert.AreEqual(0.04f, result.RelativeDisplacementM.Value, ToleranceM,
                    "observation must be derived from transforms, not the target");
            }
            finally
            {
                UnityEngine.Object.Destroy(lab.targetMarker.gameObject);
            }
        }

        [Test]
        public void MissingReferencesAreFlaggedInvalidNotThrowing()
        {
            lab.objectTransform = null;
            Assert.IsTrue(lab.BeginTrial("missing-object"));
            Assert.IsFalse(lab.RecordPose(0f));
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
            StringAssert.Contains("invalid_sample", result.RejectionReason);
        }

        // ------------------------------------------------------------------
        // ASTRA-DEV-GLM-H10-151-V1: finite t_s + unit-positive-scale gates
        // ------------------------------------------------------------------

        [Test]
        public void NanTimeFirstFrameRejectsTheTrial()
        {
            Assert.IsTrue(lab.BeginTrial("nan-time"));
            Assert.IsFalse(lab.RecordPose(float.NaN), "NaN sample time must be flagged invalid");
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
            Assert.IsNull(result.RelativeDisplacementM, "rejected trial must have null scalars");
            Assert.IsNull(result.RelativePathLengthM, "rejected trial must have null scalars");
            Assert.IsNull(result.RelativeNetAngleRad, "rejected trial must have null scalars");
            StringAssert.Contains("invalid_sample", result.RejectionReason);
        }

        [Test]
        public void InfiniteTimeFirstFrameRejectsTheTrial()
        {
            Assert.IsTrue(lab.BeginTrial("infinite-time"));
            Assert.IsFalse(lab.RecordPose(float.PositiveInfinity), "infinite sample time must be flagged invalid");
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
            Assert.IsNull(result.RelativeDisplacementM);
        }

        [Test]
        public void NonUnitScaleFixtureRejectsTheTrial()
        {
            palmRoot.transform.localScale = new Vector3(2f, 1f, 1f);
            Assert.IsTrue(lab.BeginTrial("non-unit-scale"));
            Assert.IsFalse(lab.RecordPose(0f), "non-unit fixture scale must be flagged invalid");
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
            Assert.IsNull(result.RelativeDisplacementM);
        }

        [Test]
        public void ReflectedScaleFixtureRejectsTheTrial()
        {
            palmRoot.transform.localScale = new Vector3(-1f, 1f, 1f);
            Assert.IsTrue(lab.BeginTrial("reflected-scale"));
            Assert.IsFalse(lab.RecordPose(0f), "reflected (negative) scale must be flagged invalid");
            var result = lab.CompleteTrial();
            Assert.AreEqual("rejected", result.Status);
        }

        [Test]
        public void PureFixtureGateRejectsBadTimeAndScale()
        {
            Assert.IsFalse(PalmTranslationLab.IsFixtureFrameValid(
                float.NaN, Vector3.one, Vector3.one), "NaN time must fail the fixture gate");
            Assert.IsFalse(PalmTranslationLab.IsFixtureFrameValid(
                0f, new Vector3(2f, 1f, 1f), Vector3.one), "non-unit palm scale must fail the fixture gate");
            Assert.IsFalse(PalmTranslationLab.IsFixtureFrameValid(
                0f, Vector3.one, new Vector3(1f, 1f, -1f)), "reflected object scale must fail the fixture gate");
            Assert.IsTrue(PalmTranslationLab.IsFixtureFrameValid(
                0f, Vector3.one, Vector3.one), "finite time + unit positive scale must pass");
        }

        [Test]
        public void CompleteTrialIsIdempotentExactlyOneResultPerTrial()
        {
            objectRoot.transform.position = new Vector3(0.02f, 0f, 0f);
            Assert.IsTrue(lab.BeginTrial("idempotent"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.position = new Vector3(-0.02f, 0f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));

            var first = lab.CompleteTrial();
            var second = lab.CompleteTrial();
            Assert.AreSame(first, second, "exactly one result per trial");
        }

        // ------------------------------------------------------------------
        // Trace contract: inhand-palm-motion/v1
        // ------------------------------------------------------------------

        [Test]
        public void ExportTraceCarriesContractSchemaAndSamples()
        {
            objectRoot.transform.position = new Vector3(0.02f, 0f, 0f);
            Assert.IsTrue(lab.BeginTrial("trace-contract"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.position = new Vector3(-0.02f, 0f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));
            lab.CompleteTrial();

            string json = lab.ExportTraceJson();
            StringAssert.Contains("\"schema\": \"inhand-palm-motion/v1\"", json);
            StringAssert.Contains("\"case_id\": \"trace-contract\"", json);
            StringAssert.Contains("\"fixture_kind\": \"synthetic\"", json);
            StringAssert.Contains("\"status\": \"completed\"", json);
            StringAssert.Contains("\"relative_displacement_m\":", json);
        }

        [Test]
        public void ExportTraceRejectCaseUsesNullScalars()
        {
            Assert.IsTrue(lab.BeginTrial("trace-rejected"));
            Assert.IsTrue(lab.RecordPose(0f));
            lab.CompleteTrial();

            string json = lab.ExportTraceJson();
            StringAssert.Contains("\"status\": \"rejected\"", json);
            StringAssert.Contains("\"relative_displacement_m\": null", json);
        }

        [Test]
        public void ExportTraceWritesFileOnDisk()
        {
            objectRoot.transform.position = new Vector3(0.02f, 0f, 0f);
            Assert.IsTrue(lab.BeginTrial("trace-file"));
            Assert.IsTrue(lab.RecordPose(0f));
            objectRoot.transform.position = new Vector3(-0.02f, 0f, 0f);
            Assert.IsTrue(lab.RecordPose(1f));
            lab.CompleteTrial();

            string path = System.IO.Path.Combine(Application.temporaryCachePath, "palm-translation-trace.json");
            lab.ExportTrace(path);
            StringAssert.Contains("inhand-palm-motion/v1", System.IO.File.ReadAllText(path));
        }
    }
}
