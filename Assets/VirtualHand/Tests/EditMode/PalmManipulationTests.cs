using System;
using System.Collections.Generic;
using System.Linq;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Manipulation;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class PalmManipulationTests
    {
        const string HandsPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const float PositionToleranceM = 1e-6f;
        const float MathAngleToleranceRad = 1e-5f;
        const float TransformAngleToleranceRad = 2e-3f;

        GameObject _root;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("PalmManipulationTests");
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null)
                UnityEngine.Object.DestroyImmediate(_root);
        }

        [Test]
        public void RigidPoseCapture_IgnoresMirroredAndNonUnitTransformScale()
        {
            Transform palm = Child("Palm");
            Transform value = Child("Object");
            palm.SetPositionAndRotation(new Vector3(1.2f, -0.4f, 2.1f),
                Quaternion.Euler(23f, -41f, 17f));
            palm.localScale = new Vector3(-2f, 3f, 0.25f);
            value.localScale = new Vector3(4f, -0.5f, 2f);

            Vector3 expectedRelativePosition = new Vector3(0.12f, -0.08f, 0.21f);
            Quaternion expectedRelativeRotation = Quaternion.AngleAxis(63f,
                new Vector3(1f, 2f, -1f).normalized);
            value.SetPositionAndRotation(
                palm.position + palm.rotation * expectedRelativePosition,
                palm.rotation * expectedRelativeRotation);

            Assert.IsTrue(PalmRelativePoseSample.TryCapture("rigid-scale", "S000", 17,
                0.25d, FingerContactHand.Left, 101, PalmObjectShape.Sphere,
                palm, value, 0d, out PalmRelativePoseSample sample),
                sample.InvalidReason);

            AssertVector(expectedRelativePosition, sample.PalmRelativePositionM);
            Assert.That(PalmRelativePoseSample.GeodesicAngleRad(expectedRelativeRotation,
                sample.PalmRelativeRotation), Is.LessThan(TransformAngleToleranceRad));
            Assert.That(Vector3.Distance(palm.InverseTransformPoint(value.position),
                    expectedRelativePosition), Is.GreaterThan(0.01f),
                "the test must distinguish rigid-pose math from scale-sensitive " +
                "Transform.InverseTransformPoint");
        }

        [Test]
        public void TimedRigidPosePair_RejectsTimestampMismatchWithoutInterpolation()
        {
            var palm = new TimedRigidPose(1.000d, new Vector3(0.1f, 0.2f, 0.3f),
                Quaternion.identity);
            var value = new TimedRigidPose(1.015d, new Vector3(0.2f, 0.2f, 0.3f),
                Quaternion.identity);

            Assert.IsFalse(PalmRelativePoseSample.TryCreate("timestamp-pair", "S000", 3,
                FingerContactHand.Right, 7, PalmObjectShape.Cube, palm, value,
                0.001d, out PalmRelativePoseSample sample));
            Assert.IsFalse(sample.Valid);
            Assert.AreEqual("pose_timestamp_mismatch", sample.InvalidReason);
            Assert.AreEqual(palm.TimestampS, sample.TimestampS, 1e-12d);
        }

        [Test]
        public void AcceptedRecorderSplit_PreservesLegacyModeGateAndDelegatesValidation()
        {
            var key = new RoutedHandObservationKey(FingerContactHand.Left, 1, 1, 0d);
            var objectObservation = new TimedObjectPoseObservation(101, "sphere",
                PalmObjectShape.Sphere,
                new TimedRigidPose(0d, Vector3.zero, Quaternion.identity));

            PalmManipulationRecorder legacy =
                Child("LegacyRecorder").gameObject.AddComponent<PalmManipulationRecorder>();
            Assert.AreEqual(PalmAcceptedObservationRecorder.SchemaVersion,
                PalmManipulationRecorder.AcceptedRuntimeSchema);
            Assert.IsFalse(legacy.TryRecordAcceptedRuntimeObservation(null, key, null,
                objectObservation, "legacy", "S000", out _, out string modeReason));
            Assert.AreEqual("accepted_runtime_mode_required", modeReason);

            legacy.captureMode = PalmManipulationCaptureMode.AcceptedRuntimeObservation;
            Assert.IsFalse(legacy.TryRecordAcceptedRuntimeObservation(null, key, null,
                objectObservation, "legacy", "S000", out _, out string hostReason));
            Assert.AreEqual("missing_host", hostReason);
            Assert.IsEmpty(legacy.AcceptedRuntimeObservations);
            Assert.AreEqual(string.Empty, legacy.BuildAcceptedRuntimeNdjson());

            PalmAcceptedObservationRecorder dedicated = Child("AcceptedRecorder")
                .gameObject.AddComponent<PalmAcceptedObservationRecorder>();
            Assert.IsFalse(dedicated.TryRecordAcceptedRuntimeObservation(null, key, null,
                objectObservation, "dedicated", "S000", out _,
                out string dedicatedReason));
            Assert.AreEqual("missing_host", dedicatedReason);
            Assert.IsEmpty(dedicated.AcceptedRuntimeObservations);
        }

        [TestCase(0, 17, 101, "invalid_timestamp")]
        [TestCase(1, 0, 101, "invalid_source_epoch")]
        [TestCase(1, 17, 0, "invalid_object_id")]
        public void CaptureRejectsInvalidIdentityAndTime(int tick, int epoch, int objectId,
            string reason)
        {
            var pose = new TimedRigidPose(tick - 1d, Vector3.zero, Quaternion.identity);
            Assert.IsFalse(PalmRelativePoseSample.TryCreate("track", "S001", epoch,
                FingerContactHand.Left, objectId, PalmObjectShape.Sphere, pose, pose,
                0d, out PalmRelativePoseSample sample));
            Assert.AreEqual(reason, sample.InvalidReason);
        }

        [Test]
        public void QuaternionMath_TreatsQAndNegatedQAsSameRotation()
        {
            Quaternion q = Quaternion.AngleAxis(220f,
                new Vector3(1f, -2f, 3f).normalized);
            Quaternion negativeQ = new Quaternion(-q.x, -q.y, -q.z, -q.w);

            Assert.That(PalmRelativePoseSample.GeodesicAngleRad(q, negativeQ),
                Is.EqualTo(0f).Within(MathAngleToleranceRad));
            Quaternion canonicalQ = PalmRelativePoseSample.Canonicalize(q);
            Quaternion canonicalNegativeQ = PalmRelativePoseSample.Canonicalize(negativeQ);
            Assert.That(canonicalQ.x, Is.EqualTo(canonicalNegativeQ.x).Within(1e-6f));
            Assert.That(canonicalQ.y, Is.EqualTo(canonicalNegativeQ.y).Within(1e-6f));
            Assert.That(canonicalQ.z, Is.EqualTo(canonicalNegativeQ.z).Within(1e-6f));
            Assert.That(canonicalQ.w, Is.EqualTo(canonicalNegativeQ.w).Within(1e-6f));
        }

        [Test]
        public void ShortestAxisAngle_ReportsNormalizedAxisAndRadians()
        {
            Vector3 expectedAxis = new Vector3(2f, -1f, 3f).normalized;
            Quaternion rotation = Quaternion.AngleAxis(120f, expectedAxis);

            Assert.IsTrue(PalmRelativePoseSample.TryShortestAxisAngle(rotation,
                out Vector3 axis, out float angleRad));
            AssertVector(expectedAxis, axis);
            Assert.That(axis.magnitude, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(angleRad, Is.EqualTo(2f * Mathf.PI / 3f)
                .Within(MathAngleToleranceRad));
        }

        [Test]
        public void TranslationRecords_AreDeterministicAndPreserveRelativeMotionContract()
        {
            PalmManipulationRecorder recorder = CreateRecorder(
                PalmManipulationExperiment.Translation);

            string firstNdjson = recorder.BuildNdjson();
            string secondNdjson = recorder.BuildNdjson();
            Assert.AreEqual(firstNdjson, secondNdjson,
                "identical configuration must serialize byte-identical records");

            IReadOnlyList<PalmManipulationRecord> records =
                recorder.CaptureDeterministicRecords();
            AssertRecordEnvelope(records, PalmManipulationRecorder.TranslationSchema);
            Assert.AreEqual(7 * recorder.samplesPerTrajectory, records.Count);

            PalmManipulationRecord xEnd = Last(records, "translation-x");
            AssertVector(Vector3.right * 0.025f, xEnd.RelativeDisplacementM);
            Assert.That(xEnd.RelativeDisplacementNormM,
                Is.EqualTo(0.025f).Within(PositionToleranceM));

            PalmManipulationRecord synchronous = Last(records,
                "palm-object-synchronous-translation");
            Assert.That(synchronous.PalmWorldDisplacementM.magnitude,
                Is.GreaterThan(0.01f));
            AssertVector(synchronous.PalmWorldDisplacementM,
                synchronous.ObjectWorldDisplacementM);
            AssertVector(Vector3.zero, synchronous.RelativeDisplacementM);

            PalmManipulationRecord fixedRelative = Last(records,
                "object-palm-relative-fixed");
            Assert.That(fixedRelative.ObjectWorldDisplacementM.magnitude,
                Is.GreaterThan(0.01f));
            AssertVector(Vector3.zero, fixedRelative.RelativeDisplacementM);
        }

        [Test]
        public void RotationRecords_AreDeterministicAndPreserveObservabilityContract()
        {
            PalmManipulationRecorder recorder = CreateRecorder(
                PalmManipulationExperiment.Rotation);

            string firstNdjson = recorder.BuildNdjson();
            string secondNdjson = recorder.BuildNdjson();
            Assert.AreEqual(firstNdjson, secondNdjson,
                "identical configuration must serialize byte-identical records");

            IReadOnlyList<PalmManipulationRecord> records =
                recorder.CaptureDeterministicRecords();
            AssertRecordEnvelope(records, PalmManipulationRecorder.RotationSchema);
            Assert.AreEqual(7 * recorder.samplesPerTrajectory, records.Count);

            PalmManipulationRecord xEnd = Last(records, "rotation-x");
            Assert.IsTrue(xEnd.HasRotationAxis);
            AssertVector(Vector3.right, xEnd.RotationAxisPalmUnit);
            Assert.That(xEnd.RotationAngleRad,
                Is.EqualTo(Mathf.PI * 0.5f).Within(TransformAngleToleranceRad));
            Assert.That(xEnd.CumulativeRotationRad,
                Is.EqualTo(Mathf.PI * 0.5f).Within(TransformAngleToleranceRad));
            Assert.That(PalmRelativePoseSample.GeodesicAngleRad(
                    xEnd.PalmFrameDeltaQuaternion,
                    Quaternion.AngleAxis(90f, Vector3.right)),
                Is.LessThan(TransformAngleToleranceRad));
            Assert.That(xEnd.ExpectedCumulativeRotationRad,
                Is.EqualTo(xEnd.CumulativeRotationRad).Within(TransformAngleToleranceRad));
            Assert.That(xEnd.CumulativeAngularErrorRad,
                Is.LessThan(TransformAngleToleranceRad));

            foreach (PalmManipulationRecord sphere in records.Where(record =>
                         record.ObjectShape == PalmObjectShape.Sphere))
            {
                Assert.AreEqual("transform_only_geometry_unobservable",
                    sphere.OrientationObservability);
                Assert.IsFalse(sphere.AxialSpinObservable);
                Assert.IsFalse(sphere.MarkerEnabled);
            }

            foreach (PalmManipulationRecord cylinder in records.Where(record =>
                         record.ObjectShape == PalmObjectShape.Cylinder))
            {
                Assert.AreEqual("full_with_asymmetric_marker",
                    cylinder.OrientationObservability);
                Assert.IsTrue(cylinder.HasSymmetryAxis);
                AssertVector(Vector3.up, cylinder.SymmetryAxisObjectUnit);
                Assert.IsTrue(cylinder.AxialSpinObservable);
                Assert.IsTrue(cylinder.MarkerEnabled);
                Assert.IsTrue(cylinder.HasMarkerPose);
            }

            PalmManipulationRecord synchronous = Last(records,
                "palm-object-synchronous-rotation");
            Assert.That(synchronous.RotationAngleRad,
                Is.EqualTo(0f).Within(TransformAngleToleranceRad));
            Assert.That(synchronous.CumulativeRotationRad,
                Is.EqualTo(0f).Within(TransformAngleToleranceRad));
        }

        [TestCase(false, "axial_symmetry_without_marker")]
        [TestCase(true, "marker_on_symmetry_axis")]
        public void CylinderAxisDoesNotEstablishAxialSpin(bool keepMarker, string reason)
        {
            PalmManipulationRecorder recorder = CreateRecorder(PalmManipulationExperiment.Rotation);
            Transform marker = recorder.objects.Single(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Cylinder)
                .transform.Find("OrientationMarker");
            if (keepMarker)
                marker.localPosition = Vector3.up * 0.01f;
            else
                UnityEngine.Object.DestroyImmediate(marker.gameObject);

            var record = Last(recorder.CaptureDeterministicRecords(), "rotation-y");
            Assert.IsTrue(record.Validity);
            Assert.IsTrue(record.HasSymmetryAxis);
            Assert.AreEqual(keepMarker, record.HasMarkerPose);
            Assert.IsFalse(record.AxialSpinObservable);
            Assert.AreEqual(reason, record.OrientationUnobservableReason);
        }

        [TestCase("Assets/VirtualHand/Experiments/PalmManipulation/PalmTranslationLab.unity",
            PalmManipulationExperiment.Translation, 3)]
        [TestCase("Assets/VirtualHand/Experiments/PalmManipulation/PalmRotationLab.unity",
            PalmManipulationExperiment.Rotation, 2)]
        public void BuiltScene_UsesActualElenaPalmReferencesAndValidReplay(string scenePath,
            PalmManipulationExperiment experiment, int expectedObjectCount)
        {
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            PalmManipulationRecorder recorder = scene.GetRootGameObjects()
                .SelectMany(value => value.GetComponentsInChildren<PalmManipulationRecorder>(true))
                .Single();
            Assert.AreEqual(experiment, recorder.experiment);
            Assert.AreEqual(2, recorder.handSamplers.Length);
            Assert.AreEqual(expectedObjectCount, recorder.objects.Length);

            GameObject hands = scene.GetRootGameObjects()
                .SelectMany(value => value.GetComponentsInChildren<Transform>(true))
                .Select(value => value.gameObject)
                .Single(value => value.name == "ElenaHands_ActualAsset");
            UnityEngine.Object source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(hands);
            Assert.IsNotNull(source, "the scene must retain the actual hands prefab link");
            Assert.AreEqual(HandsPrefabPath,
                AssetDatabase.GetAssetPath(source).Replace('\\', '/'));

            foreach (ElenaSkinContactSampler sampler in recorder.handSamplers)
            {
                Assert.IsTrue(sampler.TryResolve(out string reason), reason);
                Assert.IsNotNull(sampler.PalmReference);
                Assert.IsTrue(ElenaNativeRigProfile.MatchesBone(
                    sampler.PalmReference.name, "hand.R_02"));
                Assert.AreEqual(sampler.hand == FingerContactHand.Left,
                    sampler.handDriver.IsMirrored);
            }
            foreach (GraspGeometryTarget target in recorder.objects)
            {
                Assert.IsTrue(target.TryValidate(out string reason), reason);
                AssertVector(Vector3.one, target.transform.lossyScale);
            }

            IReadOnlyList<PalmManipulationRecord> records =
                recorder.CaptureDeterministicRecords();
            Assert.AreEqual(7 * recorder.samplesPerTrajectory, records.Count);
            Assert.IsTrue(records.All(value => value.Validity));
            Assert.IsTrue(records.All(value => value.SourceType ==
                PalmRelativePoseSample.SourceReplay));
        }

        PalmManipulationRecorder CreateRecorder(PalmManipulationExperiment experiment)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(prefab, "Elena hands prefab is required by the recorder contract");
            GameObject hands = UnityEngine.Object.Instantiate(prefab, _root.transform);
            hands.name = "ElenaHands";

            HandRigDriver[] drivers = hands.GetComponentsInChildren<HandRigDriver>(true);
            Assert.AreEqual(2, drivers.Length);
            var samplers = new List<ElenaSkinContactSampler>(2);
            foreach (HandRigDriver driver in drivers)
            {
                ElenaSkinContactSampler sampler =
                    driver.GetComponent<ElenaSkinContactSampler>() ??
                    driver.gameObject.AddComponent<ElenaSkinContactSampler>();
                sampler.hand = driver.IsMirrored
                    ? FingerContactHand.Left
                    : FingerContactHand.Right;
                sampler.handDriver = driver;
                Assert.IsTrue(sampler.TryResolve(out string reason),
                    sampler.hand + ":" + reason);
                samplers.Add(sampler);
            }

            GraspGeometryTarget sphere = CreateTarget("Sphere", 101,
                GraspGeometryTarget.SurfaceShape.Sphere, new Vector3(-0.12f, 1.1f, 0.35f));
            GraspGeometryTarget cube = CreateTarget("Cube", 102,
                GraspGeometryTarget.SurfaceShape.Box, new Vector3(0f, 1.1f, 0.35f));
            GraspGeometryTarget cylinder = CreateTarget("Cylinder", 103,
                GraspGeometryTarget.SurfaceShape.Cylinder, new Vector3(0.12f, 1.1f, 0.35f));
            if (experiment == PalmManipulationExperiment.Rotation)
            {
                Transform marker = Child("OrientationMarker", cylinder.transform);
                marker.localPosition = new Vector3(cylinder.cylinderRadiusM, 0f, 0f);
            }

            PalmManipulationRecorder recorder =
                Child("Recorder").gameObject.AddComponent<PalmManipulationRecorder>();
            recorder.experiment = experiment;
            recorder.handSamplers = samplers.ToArray();
            recorder.objects = experiment == PalmManipulationExperiment.Translation
                ? new[] { sphere, cube, cylinder }
                : new[] { sphere, cylinder };
            recorder.samplesPerTrajectory = 3;
            recorder.sampleIntervalS = 0.125d;
            recorder.sourceEpoch = 17;
            recorder.timestampToleranceS = 1e-6d;
            recorder.playOnStart = false;
            return recorder;
        }

        GraspGeometryTarget CreateTarget(string name, int objectId,
            GraspGeometryTarget.SurfaceShape shape, Vector3 position)
        {
            Transform transform = Child(name);
            transform.position = position;
            var target = transform.gameObject.AddComponent<GraspGeometryTarget>();
            target.objectId = objectId;
            target.targetId = name.ToLowerInvariant();
            target.shape = shape;
            Assert.IsTrue(target.TryValidate(out string reason), reason);
            return target;
        }

        Transform Child(string name, Transform parent = null)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent != null ? parent : _root.transform, false);
            return child.transform;
        }

        static PalmManipulationRecord Last(IEnumerable<PalmManipulationRecord> records,
            string trajectoryId) => records.Where(record =>
                string.Equals(record.TrajectoryId, trajectoryId, StringComparison.Ordinal))
            .OrderBy(record => record.TimestampS).Last();

        static void AssertRecordEnvelope(IReadOnlyList<PalmManipulationRecord> records,
            string schema)
        {
            Assert.IsNotEmpty(records);
            Assert.AreEqual(records.Count, records.Select(record =>
                record.TrajectoryId + "/" + record.SampleId).Distinct().Count(),
                "trajectory_id/sample_id is the deterministic record identity");
            foreach (PalmManipulationRecord record in records)
            {
                Assert.AreEqual(schema, record.SchemaVersion);
                Assert.AreEqual(17, record.SourceEpoch);
                Assert.AreEqual(PalmRelativePoseSample.SourceReplay, record.SourceType);
                Assert.AreEqual(PalmManipulationRecorder.PoseSource, record.PoseSource);
                Assert.IsTrue(record.Validity, record.TrajectoryId + "/" +
                    record.SampleId + ":" + record.InvalidReason);
                Assert.IsEmpty(record.InvalidReason);
                Assert.IsFalse(string.IsNullOrWhiteSpace(record.TrajectoryId));
                Assert.IsFalse(string.IsNullOrWhiteSpace(record.SampleId));
                Assert.That(record.TimestampS, Is.GreaterThanOrEqualTo(0d));
                Assert.IsTrue(PalmRelativePoseSample.IsFinite(record.PalmRelativePositionM));
                Assert.IsTrue(PalmRelativePoseSample.IsUsableRotation(
                    record.PalmRelativeRotation));
            }
        }

        static void AssertVector(Vector3 expected, Vector3 actual)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(PositionToleranceM));
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(PositionToleranceM));
            Assert.That(actual.z, Is.EqualTo(expected.z).Within(PositionToleranceM));
        }
    }
}
