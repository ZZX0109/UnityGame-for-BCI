using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Manipulation;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp
{
    /// <summary>
    /// Read-only fan-out for accepted contact and grasp outputs. The Host remains
    /// the sole queue consumer; this class only observes the arrays already
    /// drained by <see cref="ContactGraspLabDriver"/> and forwards them to the
    /// accepted diagnostic capabilities.
    /// </summary>
    public sealed class ContactGraspAcceptedDiagnostics
    {
        readonly GLMH09101GripClassifier _gripClassifier =
            new GLMH09101GripClassifier();
        readonly GLMH09102Runtime _graspPhysics = new GLMH09102Runtime();
        readonly GLMH10101Runtime _palmTransfer = new GLMH10101Runtime();
        readonly GLMH10103Runtime _fingerGait = new GLMH10103Runtime();
        readonly GLMH11101Runtime _bimanualAccounting = new GLMH11101Runtime();
        readonly List<GripShapeVerdict> _gripVerdicts =
            new List<GripShapeVerdict>();

        /// <summary>
        /// Synthetic aperture used only by the non-writing grasp diagnostics.
        /// It is never interpreted as a measured force or device observation.
        /// </summary>
        public float SyntheticAperture01 { get; }

        public IReadOnlyList<GripShapeVerdict> GripVerdicts => _gripVerdicts;
        public IReadOnlyList<string> GraspPhysicsLog => _graspPhysics.Log;
        public IReadOnlyList<TransferLogEntry> PalmTransferLog => _palmTransfer.Log;
        public IReadOnlyList<GaitLogEntry> FingerGaitLog => _fingerGait.Log;
        public IReadOnlyList<HandAccountingEntry> BimanualAccountingLog =>
            _bimanualAccounting.Log;

        public ContactGraspAcceptedDiagnostics(
            IEnumerable<GraspGeometryTarget> targets,
            float syntheticAperture01 = 0.65f)
        {
            if (targets == null) throw new ArgumentNullException(nameof(targets));
            if (!Finite(syntheticAperture01) || syntheticAperture01 < 0f ||
                syntheticAperture01 > 1f)
                throw new ArgumentOutOfRangeException(nameof(syntheticAperture01));
            SyntheticAperture01 = syntheticAperture01;

            var objectIds = new HashSet<int>();
            foreach (GraspGeometryTarget target in targets)
            {
                if (target == null)
                    throw new ArgumentException("invalid_grasp_target:missing_target",
                        nameof(targets));
                if (!target.TryValidate(out string reason))
                    throw new ArgumentException("invalid_grasp_target:" + reason,
                        nameof(targets));
                if (!objectIds.Add(target.objectId))
                    throw new ArgumentException("duplicate_object_id", nameof(targets));
                (float massKg, float friction, float sizeM) = SyntheticConfig(target);
                _graspPhysics.Register(target.objectId,
                    GraspPhysicsConfig.Default(target.objectId, massKg, friction,
                        sizeM));
            }
        }

        /// <summary>
        /// Fans out one already-drained contact batch. It never calls a Host
        /// drain method and none of the consumers can emit contact events.
        /// </summary>
        public void ObserveContacts(IReadOnlyList<FingerContactEvent> events)
        {
            if (events == null) throw new ArgumentNullException(nameof(events));
            for (int i = 0; i < events.Count; i++)
            {
                FingerContactEvent value = events[i];
                var one = new[] { value };
                _palmTransfer.Consume(one, value.Time);
                _fingerGait.Consume(one, value.Time);
            }
        }

        /// <summary>
        /// Fans out one already-drained grasp batch. Classification, synthetic
        /// diagnostics, and hand-role accounting remain downstream observers;
        /// <see cref="BimanualGraspCoordinator"/> is still the only owner.
        /// </summary>
        public void ObserveTransitions(IReadOnlyList<GraspTransition> transitions)
        {
            if (transitions == null)
                throw new ArgumentNullException(nameof(transitions));
            for (int i = 0; i < transitions.Count; i++)
            {
                GraspTransition value = transitions[i];
                var one = new[] { value };
                if (value.Type == GraspTransitionType.GraspAcquired ||
                    value.Type == GraspTransitionType.GraspMaintained)
                    _gripVerdicts.Add(_gripClassifier.Classify(value));
                _graspPhysics.ConsumeOwnerTransitions(one, SyntheticAperture01);
                _bimanualAccounting.Consume(one, value.Time);
            }
        }

        /// <summary>
        /// Supplies a recorder-accepted palm/object pair to the transfer
        /// diagnostic. The transfer runtime derives motion from the canonical
        /// relative pose and refuses epoch, identity, or time regressions.
        /// </summary>
        public bool ObserveAcceptedPalm(
            in AcceptedRuntimeObservation observation) =>
            _palmTransfer.FeedAcceptedObservation(observation);

        public GripShape LatestGripShape => _gripVerdicts.Count == 0
            ? GripShape.None : _gripVerdicts[_gripVerdicts.Count - 1].Shape;

        static (float massKg, float friction, float sizeM) SyntheticConfig(
            GraspGeometryTarget target)
        {
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere:
                    return (0.25f, 0.70f, target.sphereRadiusM * 2f);
                case GraspGeometryTarget.SurfaceShape.Box:
                    return (0.35f, 0.60f, Mathf.Max(target.boxSizeM.x,
                        Mathf.Max(target.boxSizeM.y, target.boxSizeM.z)));
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    return (0.30f, 0.65f, Mathf.Max(target.cylinderHeightM,
                        target.cylinderRadiusM * 2f));
                default:
                    return (0.20f, 0.55f, 0f);
            }
        }

        static bool Finite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
