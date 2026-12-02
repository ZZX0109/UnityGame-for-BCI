using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Manipulation
{
    /// <summary>One deterministic translation/rotation export row.</summary>
    [Serializable]
    public sealed class PalmManipulationRecord
    {
        public string SchemaVersion;
        public string TrajectoryId;
        public string SampleId;
        public long SourceEpoch;
        public double TimestampS;
        public FingerContactHand Hand;
        public int ObjectId;
        public string TargetId;
        public PalmObjectShape ObjectShape;
        public string SourceType;
        public string PoseSource;
        public Vector3 PalmWorldPositionM;
        public Quaternion PalmWorldRotation;
        public Vector3 ObjectWorldPositionM;
        public Quaternion ObjectWorldRotation;
        public Vector3 PalmRelativePositionM;
        public Quaternion PalmRelativeRotation;
        public Vector3 InitialRelativePositionM;
        public Vector3 RelativeDisplacementM;
        public float RelativeDisplacementNormM;
        public Vector3 PalmWorldDisplacementM;
        public Vector3 ObjectWorldDisplacementM;
        public float CumulativeRelativePathM;
        public Quaternion InitialRelativeRotation;
        public Quaternion DeltaQuaternion;
        public Quaternion PalmFrameDeltaQuaternion;
        public Quaternion ExpectedRelativeRotation;
        public Quaternion ExpectedDeltaQuaternion;
        public bool HasRotationAxis;
        public Vector3 RotationAxisPalmUnit;
        public float RotationAngleRad;
        public float AngularErrorRad;
        public float ExpectedCumulativeRotationRad;
        public float CumulativeAngularErrorRad;
        public float CumulativeRotationRad;
        public string OrientationObservability;
        public string OrientationUnobservableReason;
        public bool HasSymmetryAxis;
        public Vector3 SymmetryAxisObjectUnit;
        public bool AxialSpinObservable;
        public bool MarkerEnabled;
        public bool HasMarkerPose;
        public Vector3 MarkerWorldPositionM;
        public Quaternion MarkerWorldRotation;
        public Vector3 MarkerObjectLocalPositionM;
        public Quaternion MarkerObjectLocalRotation;
        public bool Validity;
        public string InvalidReason;
    }

    /// <summary>
    /// Shared R17 recorder and deterministic replay driver for palm-relative
    /// translation and rotation. It consumes the H09 Elena palm resolver and
    /// geometry targets; it owns no contact, grasp, physics or hand authority.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Neuralife/Virtual Hand/Palm Manipulation Recorder")]
    public sealed class PalmManipulationRecorder : MonoBehaviour
    {
        public const string TranslationSchema = "neuralife.palm-translation/1.0.0";
        public const string RotationSchema = "neuralife.palm-rotation/1.0.0";
        public const string AcceptedRuntimeSchema =
            "neuralife.palm-runtime-observation/1.0.0";
        public const string PoseSource = "unity_transform_replay";

        public PalmManipulationCaptureMode captureMode =
            PalmManipulationCaptureMode.DiagnosticReplay;
        public PalmManipulationExperiment experiment;
        public ElenaSkinContactSampler[] handSamplers = Array.Empty<ElenaSkinContactSampler>();
        public GraspGeometryTarget[] objects = Array.Empty<GraspGeometryTarget>();
        [Min(2)] public int samplesPerTrajectory = 11;
        [Min(0.001f)] public double sampleIntervalS = 0.1d;
        [Min(1)] public long sourceEpoch = 1;
        [Min(0f)] public double timestampToleranceS = 1e-6d;
        [Min(0)] public int previewTrajectoryIndex;
        public bool playOnStart = true;
        public string exportRelativePath;

        [Header("Visualization")]
        public Transform palmReferenceMarker;
        public LineRenderer worldTrajectoryLine;
        public LineRenderer palmRelativeTrajectoryLine;
        public LineRenderer currentRelativeDisplacementLine;
        public LineRenderer palmAxisX;
        public LineRenderer palmAxisY;
        public LineRenderer palmAxisZ;

        enum TrajectoryKind
        {
            TranslationX,
            TranslationY,
            TranslationZ,
            TranslationDiagonal,
            PalmObjectSynchronousTranslation,
            PalmMovesObjectWorldFixed,
            ObjectPalmRelativeFixed,
            RotationX,
            RotationY,
            RotationZ,
            RotationCompound,
            PalmObjectSynchronousRotation,
            ObjectPalmRelativeFixedRotation,
            ObjectRelativeRotation,
        }

        readonly struct TrajectoryDefinition
        {
            public readonly string Id;
            public readonly PalmObjectShape ObjectShape;
            public readonly FingerContactHand Hand;
            public readonly TrajectoryKind Kind;

            public TrajectoryDefinition(string id, PalmObjectShape objectShape,
                FingerContactHand hand, TrajectoryKind kind)
            {
                Id = id;
                ObjectShape = objectShape;
                Hand = hand;
                Kind = kind;
            }
        }

        readonly struct PosePlan
        {
            public readonly string TrajectoryId;
            public readonly string SampleId;
            public readonly double TimestampS;
            public readonly Pose Palm;
            public readonly Pose Object;

            public PosePlan(string trajectoryId, string sampleId, double timestampS,
                Pose palm, Pose value)
            {
                TrajectoryId = trajectoryId;
                SampleId = sampleId;
                TimestampS = timestampS;
                Palm = palm;
                Object = value;
            }
        }

        Pose _playbackRootBase;
        Pose _playbackPalmBase;
        Pose _playbackObjectBase;
        HandRigDriver _playbackDriver;
        GraspGeometryTarget _playbackTarget;
        Transform _playbackPalm;
        Transform _playbackObject;
        List<PosePlan> _playbackPlans;
        TrajectoryDefinition _playbackDefinition;
        float _playbackStartedAt;
        bool _playbackReady;
        bool _started;
        readonly List<AcceptedRuntimeObservation> _acceptedRuntimeObservations =
            new List<AcceptedRuntimeObservation>();
        readonly HashSet<string> _acceptedRuntimeKeys = new HashSet<string>(
            StringComparer.Ordinal);

        public IReadOnlyList<AcceptedRuntimeObservation> AcceptedRuntimeObservations =>
            _acceptedRuntimeObservations;

        public IReadOnlyList<PalmManipulationRecord> CaptureDeterministicRecords()
        {
            if (captureMode != PalmManipulationCaptureMode.DiagnosticReplay)
                throw new InvalidOperationException("diagnostic_replay_mode_required");
            ValidateConfiguration();
            var records = new List<PalmManipulationRecord>();
            TrajectoryDefinition[] definitions = Definitions();

            var originalHandRoots = new Dictionary<HandRigDriver, Pose>();
            foreach (ElenaSkinContactSampler sampler in handSamplers)
                if (sampler != null && sampler.handDriver != null &&
                    !originalHandRoots.ContainsKey(sampler.handDriver))
                    originalHandRoots.Add(sampler.handDriver, ReadPose(sampler.handDriver.transform));
            var originalObjects = objects.Where(value => value != null)
                .ToDictionary(value => value, value => ReadPose(value.transform));

            try
            {
                foreach (TrajectoryDefinition definition in definitions)
                {
                    ElenaSkinContactSampler sampler = Sampler(definition.Hand);
                    GraspGeometryTarget target = Target(definition.ObjectShape);
                    RestoreAll(originalHandRoots, originalObjects);

                    Transform palm = sampler.PalmReference;
                    HandRigDriver driver = sampler.handDriver;
                    Pose rootBase = ReadPose(driver.transform);
                    Pose palmBase = ReadPose(palm);
                    Pose objectBase = ReadPose(target.transform);
                    List<PosePlan> plans = BuildPlans(definition, palmBase, objectBase);
                    var samples = new List<PalmRelativePoseSample>(plans.Count);

                    for (int i = 0; i < plans.Count; i++)
                    {
                        ApplyPalmPose(driver.transform, palmBase, rootBase, plans[i].Palm);
                        target.transform.SetPositionAndRotation(plans[i].Object.position,
                            plans[i].Object.rotation);
                        PalmRelativePoseSample.TryCapture(plans[i].TrajectoryId,
                            plans[i].SampleId, sourceEpoch, plans[i].TimestampS,
                            definition.Hand, target.objectId,
                            ShapeOf(target), palm, target.transform, timestampToleranceS,
                            out PalmRelativePoseSample sample);
                        samples.Add(sample);
                    }

                    AppendRecords(records, definition, target, samples, plans);
                }
            }
            finally
            {
                RestoreAll(originalHandRoots, originalObjects);
            }
            return records;
        }

        void ValidateConfiguration()
        {
            if (samplesPerTrajectory < 2)
                throw new InvalidOperationException("samples_per_trajectory_must_be_at_least_two");
            if (!PalmRelativePoseSample.IsFinite(sampleIntervalS) || sampleIntervalS <= 0d)
                throw new InvalidOperationException("invalid_sample_interval");
            if (sourceEpoch <= 0)
                throw new InvalidOperationException("invalid_source_epoch");
            if (!PalmRelativePoseSample.IsFinite(timestampToleranceS) || timestampToleranceS < 0d)
                throw new InvalidOperationException("invalid_timestamp_tolerance");
            if (handSamplers == null || handSamplers.Length < 2)
                throw new InvalidOperationException("two_elena_hand_samplers_required");
            foreach (FingerContactHand hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
            {
                if (handSamplers.Count(value => value != null && value.hand == hand) != 1)
                    throw new InvalidOperationException("exactly_one_hand_sampler_required:" + hand);
                ElenaSkinContactSampler sampler = Sampler(hand);
                if (!sampler.TryResolve(out string reason) || sampler.PalmReference == null)
                    throw new InvalidOperationException(hand + "_palm_unavailable:" + reason);
                if (Application.isPlaying &&
                    (sampler.GetComponentsInParent<ControllerHandPair>(true).Any(value => value.isActiveAndEnabled) ||
                     sampler.GetComponentsInParent<HandInputRouter>(true).Any(value => value.isActiveAndEnabled)))
                    throw new InvalidOperationException(hand + "_live_control_must_be_disabled_for_replay");
            }
            PalmObjectShape[] requiredShapes = experiment == PalmManipulationExperiment.Translation
                ? new[] { PalmObjectShape.Sphere, PalmObjectShape.Cube, PalmObjectShape.Cylinder }
                : new[] { PalmObjectShape.Sphere, PalmObjectShape.Cylinder };
            if (objects == null || objects.Length != requiredShapes.Length ||
                objects.Any(value => value == null || !value.SurfaceValidity ||
                                     !requiredShapes.Contains(ShapeOf(value))))
                throw new InvalidOperationException("configured_geometry_targets_required");
            foreach (PalmObjectShape requiredShape in requiredShapes)
                if (objects.Count(value => ShapeOf(value) == requiredShape) != 1)
                    throw new InvalidOperationException("exactly_one_target_required:" + requiredShape);
            if (objects.Select(value => value.objectId).Distinct().Count() != objects.Length)
                throw new InvalidOperationException("duplicate_object_id");
            if (objects.Select(value => value.targetId).Distinct(StringComparer.Ordinal).Count() !=
                objects.Length)
                throw new InvalidOperationException("duplicate_target_id");
        }

        TrajectoryDefinition[] Definitions()
        {
            if (experiment == PalmManipulationExperiment.Translation)
            {
                return new[]
                {
                    D("translation-x", PalmObjectShape.Sphere, FingerContactHand.Left, TrajectoryKind.TranslationX),
                    D("translation-y", PalmObjectShape.Cube, FingerContactHand.Right, TrajectoryKind.TranslationY),
                    D("translation-z", PalmObjectShape.Cylinder, FingerContactHand.Left, TrajectoryKind.TranslationZ),
                    D("translation-diagonal", PalmObjectShape.Sphere, FingerContactHand.Right, TrajectoryKind.TranslationDiagonal),
                    D("palm-object-synchronous-translation", PalmObjectShape.Cube, FingerContactHand.Left,
                        TrajectoryKind.PalmObjectSynchronousTranslation),
                    D("palm-moves-object-world-fixed", PalmObjectShape.Cylinder, FingerContactHand.Right,
                        TrajectoryKind.PalmMovesObjectWorldFixed),
                    D("object-palm-relative-fixed", PalmObjectShape.Sphere, FingerContactHand.Left,
                        TrajectoryKind.ObjectPalmRelativeFixed),
                };
            }
            return new[]
            {
                D("rotation-x", PalmObjectShape.Sphere, FingerContactHand.Left, TrajectoryKind.RotationX),
                D("rotation-y", PalmObjectShape.Cylinder, FingerContactHand.Right, TrajectoryKind.RotationY),
                D("rotation-z", PalmObjectShape.Sphere, FingerContactHand.Right, TrajectoryKind.RotationZ),
                D("rotation-compound", PalmObjectShape.Cylinder, FingerContactHand.Left, TrajectoryKind.RotationCompound),
                D("palm-object-synchronous-rotation", PalmObjectShape.Sphere, FingerContactHand.Left,
                    TrajectoryKind.PalmObjectSynchronousRotation),
                D("object-palm-relative-fixed-rotation", PalmObjectShape.Cylinder, FingerContactHand.Right,
                    TrajectoryKind.ObjectPalmRelativeFixedRotation),
                D("object-relative-rotation", PalmObjectShape.Sphere, FingerContactHand.Right,
                    TrajectoryKind.ObjectRelativeRotation),
            };
        }

        static TrajectoryDefinition D(string id, PalmObjectShape objectShape,
            FingerContactHand hand, TrajectoryKind kind) =>
            new TrajectoryDefinition(id, objectShape, hand, kind);

        List<PosePlan> BuildPlans(TrajectoryDefinition definition, Pose palmBase,
            Pose objectBase)
        {
            Pose initialRelative = PalmRelativePoseSample.ToPalmFrame(palmBase, objectBase);
            Vector3 initialRelativePosition = initialRelative.position;
            Quaternion initialRelativeRotation = initialRelative.rotation;
            var output = new List<PosePlan>(samplesPerTrajectory);
            for (int i = 0; i < samplesPerTrajectory; i++)
            {
                float u = i / (float)(samplesPerTrajectory - 1);
                Pose palm = palmBase;
                Pose value = objectBase;
                Vector3 relativePosition = initialRelativePosition;
                Quaternion relativeRotation = initialRelativeRotation;

                switch (definition.Kind)
                {
                    case TrajectoryKind.TranslationX:
                        relativePosition += Vector3.right * (0.025f * u);
                        value = FromPalm(palm, relativePosition, relativeRotation);
                        break;
                    case TrajectoryKind.TranslationY:
                        relativePosition += Vector3.up * (0.025f * u);
                        value = FromPalm(palm, relativePosition, relativeRotation);
                        break;
                    case TrajectoryKind.TranslationZ:
                        relativePosition += Vector3.forward * (0.025f * u);
                        value = FromPalm(palm, relativePosition, relativeRotation);
                        break;
                    case TrajectoryKind.TranslationDiagonal:
                        relativePosition += new Vector3(1f, 1f, 1f).normalized * (0.03f * u);
                        value = FromPalm(palm, relativePosition, relativeRotation);
                        break;
                    case TrajectoryKind.PalmObjectSynchronousTranslation:
                    {
                        Vector3 shift = new Vector3(0.025f, 0.012f, -0.008f) * u;
                        palm.position += shift;
                        value.position += shift;
                        break;
                    }
                    case TrajectoryKind.PalmMovesObjectWorldFixed:
                        palm.position += new Vector3(0.03f, 0.01f, 0f) * u;
                        break;
                    case TrajectoryKind.ObjectPalmRelativeFixed:
                        palm.position += new Vector3(0.015f, 0.01f, 0.01f) * u;
                        palm.rotation = palmBase.rotation * Quaternion.AngleAxis(35f * u, Vector3.up);
                        value = FromPalm(palm, initialRelativePosition, initialRelativeRotation);
                        break;
                    case TrajectoryKind.RotationX:
                        relativeRotation = Quaternion.AngleAxis(90f * u, Vector3.right) * initialRelativeRotation;
                        value = FromPalm(palm, relativePosition, relativeRotation);
                        break;
                    case TrajectoryKind.RotationY:
                        relativeRotation = Quaternion.AngleAxis(120f * u, Vector3.up) * initialRelativeRotation;
                        value = FromPalm(palm, relativePosition, relativeRotation);
                        break;
                    case TrajectoryKind.RotationZ:
                        relativeRotation = Quaternion.AngleAxis(90f * u, Vector3.forward) * initialRelativeRotation;
                        value = FromPalm(palm, relativePosition, relativeRotation);
                        break;
                    case TrajectoryKind.RotationCompound:
                        relativeRotation = Quaternion.AngleAxis(120f * u,
                            new Vector3(1f, 1f, 1f).normalized) * initialRelativeRotation;
                        value = FromPalm(palm, relativePosition, relativeRotation);
                        break;
                    case TrajectoryKind.PalmObjectSynchronousRotation:
                        palm.rotation = palmBase.rotation * Quaternion.AngleAxis(70f * u, Vector3.up);
                        value = FromPalm(palm, initialRelativePosition, initialRelativeRotation);
                        break;
                    case TrajectoryKind.ObjectPalmRelativeFixedRotation:
                        palm.position += new Vector3(0.01f, 0.005f, 0.012f) * u;
                        palm.rotation = palmBase.rotation * Quaternion.AngleAxis(50f * u,
                            new Vector3(1f, 1f, 0f).normalized);
                        value = FromPalm(palm, initialRelativePosition, initialRelativeRotation);
                        break;
                    case TrajectoryKind.ObjectRelativeRotation:
                        palm.position += new Vector3(0.008f, 0f, 0.004f) * u;
                        palm.rotation = palmBase.rotation * Quaternion.AngleAxis(20f * u, Vector3.right);
                        relativeRotation = Quaternion.AngleAxis(135f * u, Vector3.up) * initialRelativeRotation;
                        value = FromPalm(palm, relativePosition, relativeRotation);
                        break;
                }
                string sampleId = definition.Id + "-S" +
                                  i.ToString("D3", CultureInfo.InvariantCulture);
                output.Add(new PosePlan(definition.Id, sampleId, i * sampleIntervalS,
                    palm, value));
            }
            return output;
        }

        void AppendRecords(List<PalmManipulationRecord> output,
            TrajectoryDefinition definition, GraspGeometryTarget target,
            IReadOnlyList<PalmRelativePoseSample> samples,
            IReadOnlyList<PosePlan> plans)
        {
            if (plans.Count == 0)
                throw new InvalidOperationException("trajectory_has_no_pose_plans");
            var samplesByKey = new Dictionary<string, PalmRelativePoseSample>(
                StringComparer.Ordinal);
            foreach (PalmRelativePoseSample captured in samples)
            {
                string capturedKey = PairingKey(captured.TrajectoryId, captured.SampleId,
                    captured.SourceEpoch, captured.TimestampS);
                if (!samplesByKey.TryAdd(capturedKey, captured))
                    throw new InvalidOperationException("duplicate_pose_sample_key:" + capturedKey);
            }

            PosePlan initialPlan = plans[0];
            PalmRelativePoseSample initial = MatchedSample(initialPlan, samplesByKey);
            Quaternion expectedInitialRelative = ExpectedRelative(initialPlan);
            float cumulativePath = 0f;
            float observedCumulativeRotation = 0f;
            float expectedCumulativeRotation = 0f;
            PalmRelativePoseSample previous = initial;
            Quaternion previousExpectedRelative = expectedInitialRelative;
            bool sequenceValid = initial.Valid;
            double previousTimestamp = double.NegativeInfinity;
            Transform orientationMarker = target.transform.Find("OrientationMarker");
            bool markerEnabled = ShapeOf(target) == PalmObjectShape.Cylinder &&
                                 orientationMarker != null;
            Vector3 markerLocalPosition = markerEnabled
                ? orientationMarker.localPosition : Vector3.zero;
            Quaternion markerLocalRotation = markerEnabled
                ? PalmRelativePoseSample.Canonicalize(orientationMarker.localRotation)
                : Quaternion.identity;
            bool markerObservable = markerEnabled &&
                new Vector2(markerLocalPosition.x, markerLocalPosition.z).sqrMagnitude > 1e-10f;

            for (int i = 0; i < plans.Count; i++)
            {
                PosePlan plan = plans[i];
                if (!string.Equals(plan.TrajectoryId, definition.Id,
                        StringComparison.Ordinal))
                    throw new InvalidOperationException("trajectory_plan_identity_mismatch");
                if (!PalmRelativePoseSample.IsFinite(plan.TimestampS) ||
                    (i > 0 && plan.TimestampS <= previousTimestamp))
                    throw new InvalidOperationException("trajectory_plan_time_not_strictly_increasing");
                PalmRelativePoseSample sample = MatchedSample(plan, samplesByKey);
                Quaternion expectedRelative = ExpectedRelative(plan);

                if (i > 0)
                {
                    float expectedSegment = PalmRelativePoseSample.GeodesicAngleRad(
                        previousExpectedRelative, expectedRelative);
                    if (PalmRelativePoseSample.IsFinite(expectedSegment))
                        expectedCumulativeRotation += expectedSegment;
                    if (!sample.Valid || !previous.Valid)
                        sequenceValid = false;
                    if (sequenceValid)
                    {
                        cumulativePath += Vector3.Distance(previous.PalmRelativePositionM,
                            sample.PalmRelativePositionM);
                        float observedSegment = PalmRelativePoseSample.GeodesicAngleRad(
                        previous.PalmRelativeRotation, sample.PalmRelativeRotation);
                        if (PalmRelativePoseSample.IsFinite(observedSegment))
                            observedCumulativeRotation += observedSegment;
                        else
                            sequenceValid = false;
                    }
                }
                else if (!sample.Valid)
                    sequenceValid = false;

                bool rowValid = sequenceValid && initial.Valid && sample.Valid;

                Quaternion delta = rowValid
                    ? PalmRelativePoseSample.Canonicalize(
                        Quaternion.Inverse(initial.PalmRelativeRotation) *
                        sample.PalmRelativeRotation)
                    : default;
                Quaternion palmFrameDelta = rowValid
                    ? PalmRelativePoseSample.Canonicalize(sample.PalmRelativeRotation *
                        Quaternion.Inverse(initial.PalmRelativeRotation))
                    : default;
                Vector3 axis = Vector3.zero;
                float angle = 0f;
                bool hasAxis = rowValid && PalmRelativePoseSample.TryShortestAxisAngle(
                    palmFrameDelta, out axis, out angle);
                Quaternion expectedDelta = initial.Valid
                    ? PalmRelativePoseSample.Canonicalize(
                        Quaternion.Inverse(expectedInitialRelative) * expectedRelative)
                    : default;
                float angularError = rowValid
                    ? PalmRelativePoseSample.GeodesicAngleRad(delta, expectedDelta)
                    : float.NaN;
                float cumulativeAngularError = rowValid
                    ? Mathf.Abs(observedCumulativeRotation - expectedCumulativeRotation)
                    : float.NaN;
                bool cylinder = ShapeOf(target) == PalmObjectShape.Cylinder;
                bool sphere = ShapeOf(target) == PalmObjectShape.Sphere;
                string observability = sphere
                    ? "transform_only_geometry_unobservable"
                    : cylinder && markerObservable
                        ? "full_with_asymmetric_marker"
                        : cylinder
                            ? "axis_direction_only_axial_spin_unobservable"
                            : "full_shape_orientation";
                string unobservableReason = sphere
                    ? "ideal_sphere_surface_has_no_orientation"
                    : cylinder && !markerEnabled
                        ? "axial_symmetry_without_marker"
                        : cylinder && !markerObservable
                            ? "marker_on_symmetry_axis"
                            : string.Empty;
                string invalidReason = rowValid
                    ? string.Empty
                    : !initial.Valid
                        ? "invalid_initial_pose:" + initial.InvalidReason
                        : !sample.Valid
                            ? sample.InvalidReason
                            : "discontinuous_relative_pose_sequence";

                output.Add(new PalmManipulationRecord
                {
                    SchemaVersion = experiment == PalmManipulationExperiment.Translation
                        ? TranslationSchema : RotationSchema,
                    TrajectoryId = sample.TrajectoryId,
                    SampleId = sample.SampleId,
                    SourceEpoch = sample.SourceEpoch,
                    TimestampS = sample.TimestampS,
                    Hand = sample.Hand,
                    ObjectId = sample.ObjectId,
                    TargetId = target.targetId,
                    ObjectShape = sample.ObjectShape,
                    SourceType = sample.SourceType,
                    PoseSource = PoseSource,
                    PalmWorldPositionM = sample.PalmWorldPositionM,
                    PalmWorldRotation = sample.PalmWorldRotation,
                    ObjectWorldPositionM = sample.ObjectWorldPositionM,
                    ObjectWorldRotation = sample.ObjectWorldRotation,
                    PalmRelativePositionM = sample.PalmRelativePositionM,
                    PalmRelativeRotation = sample.PalmRelativeRotation,
                    InitialRelativePositionM = initial.PalmRelativePositionM,
                    RelativeDisplacementM = rowValid
                        ? sample.PalmRelativePositionM - initial.PalmRelativePositionM
                        : InvalidVector(),
                    RelativeDisplacementNormM = rowValid
                        ? Vector3.Distance(sample.PalmRelativePositionM,
                            initial.PalmRelativePositionM) : float.NaN,
                    PalmWorldDisplacementM = sample.PalmWorldPositionM -
                                             initial.PalmWorldPositionM,
                    ObjectWorldDisplacementM = sample.ObjectWorldPositionM -
                                               initial.ObjectWorldPositionM,
                    CumulativeRelativePathM = cumulativePath,
                    InitialRelativeRotation = initial.PalmRelativeRotation,
                    DeltaQuaternion = delta,
                    PalmFrameDeltaQuaternion = palmFrameDelta,
                    ExpectedRelativeRotation = expectedRelative,
                    ExpectedDeltaQuaternion = expectedDelta,
                    HasRotationAxis = hasAxis,
                    RotationAxisPalmUnit = hasAxis ? axis : Vector3.zero,
                    RotationAngleRad = rowValid ? angle : float.NaN,
                    AngularErrorRad = angularError,
                    ExpectedCumulativeRotationRad = expectedCumulativeRotation,
                    CumulativeAngularErrorRad = cumulativeAngularError,
                    CumulativeRotationRad = observedCumulativeRotation,
                    OrientationObservability = observability,
                    OrientationUnobservableReason = unobservableReason,
                    HasSymmetryAxis = cylinder,
                    SymmetryAxisObjectUnit = cylinder ? Vector3.up : Vector3.zero,
                    AxialSpinObservable = cylinder && markerObservable,
                    MarkerEnabled = markerEnabled,
                    HasMarkerPose = markerEnabled && rowValid,
                    MarkerWorldPositionM = markerEnabled && rowValid
                        ? sample.ObjectWorldPositionM + sample.ObjectWorldRotation * markerLocalPosition
                        : Vector3.zero,
                    MarkerWorldRotation = markerEnabled && rowValid
                        ? PalmRelativePoseSample.Canonicalize(
                            sample.ObjectWorldRotation * markerLocalRotation)
                        : Quaternion.identity,
                    MarkerObjectLocalPositionM = markerLocalPosition,
                    MarkerObjectLocalRotation = markerLocalRotation,
                    Validity = rowValid,
                    InvalidReason = invalidReason,
                });
                previous = sample;
                previousExpectedRelative = expectedRelative;
                previousTimestamp = plan.TimestampS;
            }
        }

        PalmRelativePoseSample MatchedSample(PosePlan plan,
            IReadOnlyDictionary<string, PalmRelativePoseSample> samplesByKey)
        {
            string key = PairingKey(plan.TrajectoryId, plan.SampleId, sourceEpoch,
                plan.TimestampS);
            if (!samplesByKey.TryGetValue(key, out PalmRelativePoseSample sample))
                throw new InvalidOperationException("missing_pose_sample_key:" + key);
            return sample;
        }

        static string PairingKey(string trajectoryId, string sampleId, long epoch,
            double timestampS) => trajectoryId + "\u001f" + sampleId + "\u001f" +
            epoch.ToString(CultureInfo.InvariantCulture) + "\u001f" +
            timestampS.ToString("R", CultureInfo.InvariantCulture);

        static Quaternion ExpectedRelative(PosePlan plan) =>
            PalmRelativePoseSample.ToPalmFrame(plan.Palm, plan.Object).rotation;

        static Vector3 InvalidVector() =>
            new Vector3(float.NaN, float.NaN, float.NaN);

        public string BuildNdjson()
        {
            var builder = new StringBuilder();
            foreach (PalmManipulationRecord record in CaptureDeterministicRecords())
                builder.Append(Serialize(record)).Append('\n');
            return builder.ToString();
        }

        /// <summary>
        /// Revalidates an exact Host-accepted routed observation and records a
        /// palm-relative object pose without writing either Transform.
        /// </summary>
        public bool TryRecordAcceptedRuntimeObservation(
            VirtualHandHost host,
            in RoutedHandObservationKey expectedHand,
            GraspGeometryTarget configuredTarget,
            in TimedObjectPoseObservation objectObservation,
            string trajectoryId,
            string sampleId,
            out AcceptedRuntimeObservation accepted,
            out string invalidReason)
        {
            accepted = default;
            invalidReason = string.Empty;
            if (captureMode != PalmManipulationCaptureMode.AcceptedRuntimeObservation)
                return RuntimeFailure("accepted_runtime_mode_required", out invalidReason);
            if (host == null)
                return RuntimeFailure("missing_host", out invalidReason);
            if (string.IsNullOrWhiteSpace(trajectoryId))
                return RuntimeFailure("missing_trajectory_id", out invalidReason);
            if (string.IsNullOrWhiteSpace(sampleId))
                return RuntimeFailure("missing_sample_id", out invalidReason);
            if ((uint)expectedHand.Hand > (uint)FingerContactHand.Right)
                return RuntimeFailure("hand_mismatch", out invalidReason);
            if (expectedHand.SourceEpoch <= 0)
                return RuntimeFailure("hand_epoch_mismatch", out invalidReason);
            if (expectedHand.SourceRevision <= 0)
                return RuntimeFailure("hand_revision_mismatch", out invalidReason);
            if (!PalmRelativePoseSample.IsFinite(expectedHand.SourceTimestampS) ||
                expectedHand.SourceTimestampS < 0d)
                return RuntimeFailure("hand_source_timestamp_mismatch", out invalidReason);

            SeatedHandSide side = expectedHand.Hand == FingerContactHand.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!host.TryGetContactFrame(side, out HandTrackingFrame frame,
                                         out long epoch, out long revision))
                return RuntimeFailure("contact_frame_unavailable", out invalidReason);
            if (frame.side != side)
                return RuntimeFailure("hand_mismatch", out invalidReason);
            if (epoch != expectedHand.SourceEpoch)
                return RuntimeFailure("hand_epoch_mismatch", out invalidReason);
            if (revision != expectedHand.SourceRevision)
                return RuntimeFailure("hand_revision_mismatch", out invalidReason);
            if (BitConverter.DoubleToInt64Bits(frame.timestamp) !=
                BitConverter.DoubleToInt64Bits(expectedHand.SourceTimestampS))
                return RuntimeFailure("hand_source_timestamp_mismatch", out invalidReason);
            if (!string.Equals(frame.inputSource, "replay", StringComparison.Ordinal))
                return RuntimeFailure("unsupported_runtime_source", out invalidReason);

            FingerContactHand expectedSide = expectedHand.Hand;
            ElenaSkinContactSampler sampler = handSamplers?.FirstOrDefault(value =>
                value != null && value.hand == expectedSide);
            if (sampler == null || !sampler.TryResolve(out _) || sampler.PalmReference == null ||
                host.GetHand(side) != sampler.handDriver)
                return RuntimeFailure("hand_rig_mismatch", out invalidReason);
            if (configuredTarget == null || objects == null ||
                !objects.Contains(configuredTarget) || !configuredTarget.TryValidate(out _))
                return RuntimeFailure("unconfigured_target", out invalidReason);
            if (configuredTarget.objectId != objectObservation.ObjectId)
                return RuntimeFailure("object_id_mismatch", out invalidReason);
            if (!string.Equals(configuredTarget.targetId, objectObservation.TargetId,
                               StringComparison.Ordinal))
                return RuntimeFailure("target_id_mismatch", out invalidReason);
            if (ShapeOf(configuredTarget) != objectObservation.ObjectShape)
                return RuntimeFailure("object_shape_mismatch", out invalidReason);
            if (!PalmRelativePoseSample.IsFinite(objectObservation.WorldPose.TimestampS) ||
                objectObservation.WorldPose.TimestampS < 0d)
                return RuntimeFailure("invalid_object_timestamp", out invalidReason);

            var palmPose = new TimedRigidPose(frame.timestamp,
                sampler.PalmReference.position, sampler.PalmReference.rotation);
            if (!PalmRelativePoseSample.TryCreate(trajectoryId, sampleId,
                    expectedHand.SourceEpoch, expectedHand.Hand,
                    objectObservation.ObjectId, objectObservation.ObjectShape,
                    palmPose, objectObservation.WorldPose, timestampToleranceS,
                    out PalmRelativePoseSample relative))
                return RuntimeFailure(relative.InvalidReason, out invalidReason);

            string key = RuntimeKey(expectedHand, objectObservation);
            if (!_acceptedRuntimeKeys.Add(key))
                return RuntimeFailure("duplicate_runtime_observation", out invalidReason);
            accepted = new AcceptedRuntimeObservation(expectedHand, objectObservation,
                relative, frame.inputSource, frame.trackingOriginId);
            _acceptedRuntimeObservations.Add(accepted);
            return true;
        }

        public void ClearAcceptedRuntimeObservations()
        {
            _acceptedRuntimeObservations.Clear();
            _acceptedRuntimeKeys.Clear();
        }

        public string BuildAcceptedRuntimeNdjson()
        {
            var builder = new StringBuilder(_acceptedRuntimeObservations.Count * 768);
            foreach (AcceptedRuntimeObservation value in _acceptedRuntimeObservations)
                builder.Append(SerializeAcceptedRuntime(value)).Append('\n');
            return builder.ToString();
        }

        public string Export(string absolutePath)
        {
            if (string.IsNullOrWhiteSpace(absolutePath))
                throw new ArgumentException("export path is required", nameof(absolutePath));
            string directory = Path.GetDirectoryName(absolutePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            string ndjson = captureMode == PalmManipulationCaptureMode.AcceptedRuntimeObservation
                ? BuildAcceptedRuntimeNdjson() : BuildNdjson();
            File.WriteAllText(absolutePath, ndjson, new UTF8Encoding(false));
            return absolutePath;
        }

        [ContextMenu("Export Deterministic Palm Manipulation NDJSON")]
        public void ExportConfiguredPath()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            Export(Path.GetFullPath(Path.Combine(root, exportRelativePath)));
        }

        [ContextMenu("Refresh Palm Manipulation Visualization")]
        public void RefreshVisualization()
        {
            if (captureMode != PalmManipulationCaptureMode.DiagnosticReplay)
                return;
            IReadOnlyList<PalmManipulationRecord> all = CaptureDeterministicRecords();
            string trajectory = Definitions()[Mathf.Clamp(previewTrajectoryIndex, 0,
                Definitions().Length - 1)].Id;
            PalmManipulationRecord[] records = all.Where(value =>
                string.Equals(value.TrajectoryId, trajectory, StringComparison.Ordinal)).ToArray();
            if (records.Length == 0) return;
            SetLine(worldTrajectoryLine, records.Select(value => value.ObjectWorldPositionM));
            Pose palm = new Pose(records[0].PalmWorldPositionM, records[0].PalmWorldRotation);
            SetLine(palmRelativeTrajectoryLine, records.Select(value =>
                palm.position + palm.rotation * value.PalmRelativePositionM));
            UpdateVisuals(records[0], records[records.Length - 1]);
        }

        void Start()
        {
            _started = true;
            if (captureMode == PalmManipulationCaptureMode.DiagnosticReplay && playOnStart)
                PreparePlayback();
        }

        void OnEnable()
        {
            if (_started && captureMode == PalmManipulationCaptureMode.DiagnosticReplay &&
                playOnStart)
                PreparePlayback();
        }

        void Update()
        {
            if (captureMode != PalmManipulationCaptureMode.DiagnosticReplay)
                return;
            if (!_playbackReady || _playbackPlans == null || _playbackPlans.Count == 0)
                return;
            if (_playbackDriver == null || _playbackPalm == null || _playbackObject == null)
            {
                enabled = false;
                return;
            }
            float duration = Mathf.Max(0.001f,
                (float)(sampleIntervalS * (_playbackPlans.Count - 1)));
            float elapsed = Mathf.Repeat(Time.time - _playbackStartedAt, duration);
            int index = Mathf.Clamp(Mathf.RoundToInt(elapsed / (float)sampleIntervalS),
                0, _playbackPlans.Count - 1);
            PosePlan plan = _playbackPlans[index];
            ApplyPalmPose(_playbackDriver.transform, _playbackPalmBase,
                _playbackRootBase, plan.Palm);
            _playbackObject.SetPositionAndRotation(plan.Object.position, plan.Object.rotation);

            PalmRelativePoseSample.TryCapture(_playbackDefinition.Id,
                _playbackDefinition.Id + "-preview", sourceEpoch, elapsed,
                _playbackDefinition.Hand, _playbackTarget.objectId,
                ShapeOf(_playbackTarget), _playbackPalm,
                _playbackObject, timestampToleranceS, out PalmRelativePoseSample sample);
            if (sample.Valid)
            {
                var initial = _playbackPlans[0];
                var start = new PalmManipulationRecord
                {
                    PalmWorldPositionM = initial.Palm.position,
                    PalmWorldRotation = initial.Palm.rotation,
                    PalmRelativePositionM = PalmRelativePoseSample.WorldToPalmPoint(
                        initial.Palm, initial.Object.position),
                };
                var current = new PalmManipulationRecord
                {
                    PalmWorldPositionM = sample.PalmWorldPositionM,
                    PalmWorldRotation = sample.PalmWorldRotation,
                    PalmRelativePositionM = sample.PalmRelativePositionM,
                };
                UpdateVisuals(start, current);
            }
        }

        void OnDisable()
        {
            if (!_playbackReady) return;
            if (_playbackDriver != null)
                _playbackDriver.transform.SetPositionAndRotation(_playbackRootBase.position,
                    _playbackRootBase.rotation);
            if (_playbackObject != null)
                _playbackObject.SetPositionAndRotation(_playbackObjectBase.position,
                    _playbackObjectBase.rotation);
            _playbackReady = false;
        }

        void PreparePlayback()
        {
            if (captureMode != PalmManipulationCaptureMode.DiagnosticReplay)
                throw new InvalidOperationException("diagnostic_replay_mode_required");
            ValidateConfiguration();
            TrajectoryDefinition[] definitions = Definitions();
            _playbackDefinition = definitions[Mathf.Clamp(previewTrajectoryIndex, 0,
                definitions.Length - 1)];
            ElenaSkinContactSampler sampler = Sampler(_playbackDefinition.Hand);
            GraspGeometryTarget target = Target(_playbackDefinition.ObjectShape);
            _playbackTarget = target;
            _playbackDriver = sampler.handDriver;
            _playbackPalm = sampler.PalmReference;
            _playbackObject = target.transform;
            _playbackRootBase = ReadPose(_playbackDriver.transform);
            _playbackPalmBase = ReadPose(_playbackPalm);
            _playbackObjectBase = ReadPose(_playbackObject);
            _playbackPlans = BuildPlans(_playbackDefinition, _playbackPalmBase,
                _playbackObjectBase);
            _playbackStartedAt = Time.time;
            _playbackReady = true;
            RefreshVisualization();
        }

        void UpdateVisuals(PalmManipulationRecord initial, PalmManipulationRecord current)
        {
            Vector3 palm = current.PalmWorldPositionM;
            Quaternion rotation = current.PalmWorldRotation;
            if (palmReferenceMarker != null)
                palmReferenceMarker.SetPositionAndRotation(palm, rotation);
            const float axisLength = 0.04f;
            SetLine(palmAxisX, new[] { palm, palm + rotation * Vector3.right * axisLength });
            SetLine(palmAxisY, new[] { palm, palm + rotation * Vector3.up * axisLength });
            SetLine(palmAxisZ, new[] { palm, palm + rotation * Vector3.forward * axisLength });
            Vector3 start = palm + rotation * initial.PalmRelativePositionM;
            Vector3 end = palm + rotation * current.PalmRelativePositionM;
            SetLine(currentRelativeDisplacementLine, new[] { start, end });
        }

        static void SetLine(LineRenderer line, IEnumerable<Vector3> positions)
        {
            if (line == null) return;
            Vector3[] values = positions.ToArray();
            line.useWorldSpace = true;
            line.positionCount = values.Length;
            line.SetPositions(values);
        }

        ElenaSkinContactSampler Sampler(FingerContactHand hand)
        {
            ElenaSkinContactSampler sampler = handSamplers.FirstOrDefault(value =>
                value != null && value.hand == hand);
            if (sampler == null)
                throw new InvalidOperationException("missing_sampler:" + hand);
            return sampler;
        }

        GraspGeometryTarget Target(PalmObjectShape shape)
        {
            GraspGeometryTarget target = objects.SingleOrDefault(value =>
                value != null && ShapeOf(value) == shape);
            if (target == null)
                throw new InvalidOperationException("missing_or_duplicate_target_shape:" + shape);
            return target;
        }

        static PalmObjectShape ShapeOf(GraspGeometryTarget target)
        {
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere: return PalmObjectShape.Sphere;
                case GraspGeometryTarget.SurfaceShape.Box: return PalmObjectShape.Cube;
                case GraspGeometryTarget.SurfaceShape.Cylinder: return PalmObjectShape.Cylinder;
                default: throw new InvalidOperationException("unsupported_manipulation_shape");
            }
        }

        static Pose FromPalm(Pose palm, Vector3 relativePosition,
            Quaternion relativeRotation) => new Pose(
            palm.position + palm.rotation * relativePosition,
            PalmRelativePoseSample.Canonicalize(palm.rotation * relativeRotation));

        static Pose ReadPose(Transform value) => new Pose(value.position, value.rotation);

        static void ApplyPalmPose(Transform handRoot, Pose palmBase, Pose rootBase,
            Pose desiredPalm)
        {
            Quaternion delta = PalmRelativePoseSample.Canonicalize(
                desiredPalm.rotation * Quaternion.Inverse(palmBase.rotation));
            Vector3 rootPosition = desiredPalm.position + delta *
                                   (rootBase.position - palmBase.position);
            handRoot.SetPositionAndRotation(rootPosition,
                PalmRelativePoseSample.Canonicalize(delta * rootBase.rotation));
        }

        static void RestoreAll(IReadOnlyDictionary<HandRigDriver, Pose> hands,
            IReadOnlyDictionary<GraspGeometryTarget, Pose> targets)
        {
            foreach (KeyValuePair<HandRigDriver, Pose> pair in hands)
                pair.Key.transform.SetPositionAndRotation(pair.Value.position, pair.Value.rotation);
            foreach (KeyValuePair<GraspGeometryTarget, Pose> pair in targets)
                pair.Key.transform.SetPositionAndRotation(pair.Value.position, pair.Value.rotation);
        }

        static bool RuntimeFailure(string reason, out string invalidReason)
        {
            invalidReason = string.IsNullOrEmpty(reason) ? "unknown" : reason;
            return false;
        }

        static string RuntimeKey(in RoutedHandObservationKey hand,
                                 in TimedObjectPoseObservation value) =>
            ((int)hand.Hand).ToString(CultureInfo.InvariantCulture) + "\u001f" +
            hand.SourceEpoch.ToString(CultureInfo.InvariantCulture) + "\u001f" +
            hand.SourceRevision.ToString(CultureInfo.InvariantCulture) + "\u001f" +
            BitConverter.DoubleToInt64Bits(hand.SourceTimestampS).ToString("X16",
                CultureInfo.InvariantCulture) + "\u001f" +
            value.ObjectId.ToString(CultureInfo.InvariantCulture) + "\u001f" +
            value.TargetId + "\u001f" +
            BitConverter.DoubleToInt64Bits(value.WorldPose.TimestampS).ToString("X16",
                CultureInfo.InvariantCulture);

        static string SerializeAcceptedRuntime(AcceptedRuntimeObservation value)
        {
            PalmRelativePoseSample pose = value.RelativePose;
            var b = new StringBuilder(768).Append('{');
            Field(b, "schema_version", AcceptedRuntimeSchema).Append(',');
            Field(b, "trajectory_id", pose.TrajectoryId).Append(',');
            Field(b, "sample_id", pose.SampleId).Append(',');
            Field(b, "hand", value.HandKey.Hand.ToString().ToLowerInvariant()).Append(',');
            Number(b, "source_epoch", value.HandKey.SourceEpoch).Append(',');
            Number(b, "source_revision", value.HandKey.SourceRevision).Append(',');
            Number(b, "hand_source_timestamp_s", value.HandKey.SourceTimestampS).Append(',');
            Field(b, "input_source", value.InputSource).Append(',');
            Field(b, "tracking_origin_id", value.TrackingOriginId).Append(',');
            Number(b, "object_id", value.Object.ObjectId).Append(',');
            Field(b, "target_id", value.Object.TargetId).Append(',');
            Field(b, "object_shape", value.Object.ObjectShape.ToString().ToLowerInvariant())
                .Append(',');
            Number(b, "object_timestamp_s", value.Object.WorldPose.TimestampS).Append(',');
            Number(b, "pose_pair_skew_s", Math.Abs(value.HandKey.SourceTimestampS -
                value.Object.WorldPose.TimestampS)).Append(',');
            Vector(b, "palm_world_position_m", pose.PalmWorldPositionM).Append(',');
            QuaternionField(b, "palm_world_rotation_xyzw", pose.PalmWorldRotation).Append(',');
            Vector(b, "object_world_position_m", pose.ObjectWorldPositionM).Append(',');
            QuaternionField(b, "object_world_rotation_xyzw", pose.ObjectWorldRotation).Append(',');
            Vector(b, "object_palm_local_position_m", pose.PalmRelativePositionM).Append(',');
            QuaternionField(b, "object_palm_local_rotation_xyzw", pose.PalmRelativeRotation)
                .Append(',');
            Field(b, "source_type", PalmRelativePoseSample.SourceReplay).Append(',');
            Bool(b, "validity", pose.Valid).Append(',');
            NullableField(b, "invalid_reason", pose.Valid ? null : pose.InvalidReason);
            return b.Append('}').ToString();
        }

        static string Serialize(PalmManipulationRecord value)
        {
            var b = new StringBuilder(1536).Append('{');
            Field(b, "schema_version", value.SchemaVersion).Append(',');
            Field(b, "trajectory_id", value.TrajectoryId).Append(',');
            Field(b, "sample_id", value.SampleId).Append(',');
            Number(b, "source_epoch", value.SourceEpoch).Append(',');
            Number(b, "timestamp_s", value.TimestampS).Append(',');
            Field(b, "hand", value.Hand.ToString().ToLowerInvariant()).Append(',');
            Number(b, "object_id", value.ObjectId).Append(',');
            Field(b, "target_id", value.TargetId).Append(',');
            Field(b, "object_shape", value.ObjectShape.ToString().ToLowerInvariant()).Append(',');
            Field(b, "source_type", value.SourceType).Append(',');
            Field(b, "pose_source", value.PoseSource).Append(',');
            Field(b, "coordinate_frame", "UNITY_WORLD_AND_PALM_RIGID").Append(',');
            Field(b, "position_unit", "m").Append(',');
            Field(b, "angle_unit", "rad").Append(',');
            Field(b, "quaternion_order", "xyzw").Append(',');
            Vector(b, "palm_world_position_m", value.PalmWorldPositionM).Append(',');
            QuaternionField(b, "palm_world_rotation_xyzw", value.PalmWorldRotation).Append(',');
            Vector(b, "object_world_position_m", value.ObjectWorldPositionM).Append(',');
            QuaternionField(b, "object_world_rotation_xyzw", value.ObjectWorldRotation).Append(',');
            Vector(b, "object_palm_local_position_m", value.PalmRelativePositionM).Append(',');
            QuaternionField(b, "object_palm_local_rotation_xyzw", value.PalmRelativeRotation).Append(',');
            Vector(b, "initial_relative_position_m", value.InitialRelativePositionM).Append(',');
            Vector(b, "relative_displacement_m", value.RelativeDisplacementM).Append(',');
            Number(b, "relative_displacement_norm_m", value.RelativeDisplacementNormM).Append(',');
            Vector(b, "palm_world_displacement_m", value.PalmWorldDisplacementM).Append(',');
            Vector(b, "object_world_displacement_m", value.ObjectWorldDisplacementM).Append(',');
            Number(b, "cumulative_relative_path_m", value.CumulativeRelativePathM).Append(',');
            QuaternionField(b, "initial_relative_rotation_xyzw", value.InitialRelativeRotation).Append(',');
            QuaternionField(b, "relative_quaternion_xyzw", value.PalmRelativeRotation).Append(',');
            QuaternionField(b, "current_relative_rotation_xyzw", value.PalmRelativeRotation).Append(',');
            QuaternionField(b, "delta_quaternion_xyzw", value.DeltaQuaternion).Append(',');
            QuaternionField(b, "palm_frame_delta_quaternion_xyzw",
                value.PalmFrameDeltaQuaternion).Append(',');
            QuaternionField(b, "expected_relative_rotation_xyzw",
                value.ExpectedRelativeRotation).Append(',');
            QuaternionField(b, "expected_delta_quaternion_xyzw",
                value.ExpectedDeltaQuaternion).Append(',');
            NullableVector(b, "rotation_axis_palm_unit", value.RotationAxisPalmUnit,
                value.HasRotationAxis).Append(',');
            Number(b, "rotation_angle_rad", value.RotationAngleRad).Append(',');
            Number(b, "angular_error_rad", value.AngularErrorRad).Append(',');
            Number(b, "expected_cumulative_rotation_rad",
                value.ExpectedCumulativeRotationRad).Append(',');
            Number(b, "cumulative_angular_error_rad", value.CumulativeAngularErrorRad).Append(',');
            Number(b, "cumulative_rotation_rad", value.CumulativeRotationRad).Append(',');
            Field(b, "orientation_observability", value.OrientationObservability).Append(',');
            NullableField(b, "orientation_unobservable_reason",
                string.IsNullOrEmpty(value.OrientationUnobservableReason)
                    ? null : value.OrientationUnobservableReason).Append(',');
            NullableVector(b, "symmetry_axis", value.SymmetryAxisObjectUnit,
                value.HasSymmetryAxis).Append(',');
            NullableVector(b, "symmetry_axis_object_unit", value.SymmetryAxisObjectUnit,
                value.HasSymmetryAxis).Append(',');
            Bool(b, "axial_spin_observable", value.AxialSpinObservable).Append(',');
            Bool(b, "marker_enabled", value.MarkerEnabled).Append(',');
            NullableVector(b, "marker_world_position_m", value.MarkerWorldPositionM,
                value.HasMarkerPose).Append(',');
            NullableQuaternionField(b, "marker_world_rotation_xyzw", value.MarkerWorldRotation,
                value.HasMarkerPose).Append(',');
            NullableVector(b, "marker_object_local_position_m", value.MarkerObjectLocalPositionM,
                value.HasMarkerPose).Append(',');
            NullableQuaternionField(b, "marker_object_local_rotation_xyzw",
                value.MarkerObjectLocalRotation, value.HasMarkerPose).Append(',');
            Bool(b, "validity", value.Validity).Append(',');
            NullableField(b, "invalid_reason", value.Validity ? null : value.InvalidReason);
            return b.Append('}').ToString();
        }

        static StringBuilder Field(StringBuilder b, string name, string value) =>
            b.Append('"').Append(name).Append("\":\"").Append(Escape(value)).Append('"');
        static StringBuilder NullableField(StringBuilder b, string name, string value) =>
            value == null ? b.Append('"').Append(name).Append("\":null") : Field(b, name, value);
        static StringBuilder Number(StringBuilder b, string name, long value) =>
            b.Append('"').Append(name).Append("\":").Append(value.ToString(CultureInfo.InvariantCulture));
        static StringBuilder Number(StringBuilder b, string name, double value) =>
            b.Append('"').Append(name).Append("\":").Append(IsFiniteJson(value));
        static StringBuilder Bool(StringBuilder b, string name, bool value) =>
            b.Append('"').Append(name).Append("\":").Append(value ? "true" : "false");
        static StringBuilder Vector(StringBuilder b, string name, Vector3 value) =>
            b.Append('"').Append(name).Append("\":[").Append(F(value.x)).Append(',')
                .Append(F(value.y)).Append(',').Append(F(value.z)).Append(']');
        static StringBuilder NullableVector(StringBuilder b, string name, Vector3 value,
            bool hasValue) => hasValue ? Vector(b, name, value) :
            b.Append('"').Append(name).Append("\":null");
        static StringBuilder QuaternionField(StringBuilder b, string name, Quaternion value) =>
            b.Append('"').Append(name).Append("\":[").Append(F(value.x)).Append(',')
                .Append(F(value.y)).Append(',').Append(F(value.z)).Append(',')
                .Append(F(value.w)).Append(']');
        static StringBuilder NullableQuaternionField(StringBuilder b, string name,
            Quaternion value, bool hasValue) => hasValue ? QuaternionField(b, name, value) :
            b.Append('"').Append(name).Append("\":null");
        static string IsFiniteJson(double value) => PalmRelativePoseSample.IsFinite(value)
            ? value.ToString("R", CultureInfo.InvariantCulture) : "null";
        static string F(float value) => PalmRelativePoseSample.IsFinite(value)
            ? value.ToString("R", CultureInfo.InvariantCulture) : "null";
        static string Escape(string value) => (value ?? string.Empty)
            .Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\r", "\\r").Replace("\n", "\\n");
    }
}
