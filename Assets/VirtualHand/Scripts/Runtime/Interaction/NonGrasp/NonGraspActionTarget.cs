// GLM-H08-110 (P0): one non-grasp action target — an object id, the
// declared press finger count, an optional hand filter, and the PRESS
// GEOMETRY: a local axis with a travel range and a bounded SIMULATED
// displacement/actuation value the caller applies on a press edge.
// The press path never requires grasp ownership; the object only needs
// to be a declared non-grasp target.
using System;

namespace Neuralife.VirtualHand.Interaction.NonGrasp
{
    /// <summary>
    /// One non-grasp action target: an object id plus the declared press
    /// finger count. The optional hand filter constrains which hand may
    /// press; null = either hand.
    /// </summary>
    public sealed class NonGraspActionTarget
    {
        public int ObjectId { get; }
        /// <summary>How many simultaneous pressing fingers achieve the press.</summary>
        public int RequiredFingerCount { get; }
        /// <summary>Which hand may press this target; null = either hand.</summary>
        public FingerContactHand? HandFilter { get; }

        /// <summary>
        /// r2: the press axis in the object's LOCAL frame (unit vector on
        /// validation) and the travel bounds along it (metres, SI). The
        /// displacement a caller may apply is BOUNDED to
        /// [0, MaxTravelMeters] — a "SIMULATED" value, never a physics
        /// force claim.
        /// </summary>
        public UnityEngine.Vector3 LocalPressAxis { get; private set; }
        public double MaxTravelMeters { get; }

        /// <summary>
        /// The bounded actuation value for one achieved press: a fraction of
        /// the travel in [0, 1], scaled by MaxTravelMeters by the caller.
        /// </summary>
        public double PressActuationFraction { get; }

        public NonGraspActionTarget(int objectId, int requiredFingerCount,
            FingerContactHand? handFilter = null,
            UnityEngine.Vector3? localPressAxis = null,
            double maxTravelMeters = 0.02,
            double pressActuationFraction = 1.0)
        {
            if (objectId <= 0)
                throw new ArgumentException("objectId must be positive", nameof(objectId));
            if (requiredFingerCount < 1 || requiredFingerCount > 10)
                throw new ArgumentException("requiredFingerCount must be 1..10", nameof(requiredFingerCount));
            // r2 (review): the press geometry is part of the contract —
            // travel/actuation must be finite and positive-bounded. An
            // explicitly-passed degenerate axis is REFUSED (a zero axis
            // cannot define travel); only the C# default parameter (caller
            // omitted) gets the declared up-axis default.
            UnityEngine.Vector3 axis = localPressAxis ?? UnityEngine.Vector3.up;
            if (axis.sqrMagnitude < 1e-6f)
                throw new ArgumentException("localPressAxis must be a non-degenerate vector", nameof(localPressAxis));
            LocalPressAxis = axis.normalized;
            if (double.IsNaN(maxTravelMeters) || double.IsInfinity(maxTravelMeters)
                || maxTravelMeters <= 0.0)
                throw new ArgumentException("maxTravelMeters must be finite and positive", nameof(maxTravelMeters));
            MaxTravelMeters = maxTravelMeters;
            if (double.IsNaN(pressActuationFraction) || double.IsInfinity(pressActuationFraction)
                || pressActuationFraction <= 0.0 || pressActuationFraction > 1.0)
                throw new ArgumentException(
                    "pressActuationFraction must be finite within (0, 1]", nameof(pressActuationFraction));
            ObjectId = objectId;
            RequiredFingerCount = requiredFingerCount;
            HandFilter = handFilter;
            PressActuationFraction = pressActuationFraction;
        }

        /// <summary>
        /// The bounded SIMULATED displacement for an achieved press:
        /// actuation fraction x travel, strictly within [0, MaxTravelMeters].
        /// </summary>
        public double SimulatedPressDisplacementMeters()
            => PressActuationFraction * MaxTravelMeters;

        /// <summary>
        /// r3 (review): depth-driven SIMULATED displacement. The contact
        /// point (world metres) is projected onto the LOCAL press axis via
        /// the object's world transform, so a deeper contact yields a
        /// larger displacement instead of the constant actuation value.
        /// The result stays bounded to [0, MaxTravelMeters] and remains a
        /// SIMULATED value — never a physics force claim.
        /// </summary>
        public double SimulatedDisplacementFromContact(
            UnityEngine.Vector3 worldContactPoint,
            UnityEngine.Transform objectTransform)
        {
            if (objectTransform == null)
                return SimulatedPressDisplacementMeters();
            // Axis points along the travel direction in the object's local
            // frame; convert the contact point into that frame and project.
            UnityEngine.Vector3 local = objectTransform.InverseTransformPoint(worldContactPoint);
            double along = UnityEngine.Vector3.Dot(local, LocalPressAxis);
            // The rest surface sits at travel-origin offset; depth measured
            // from the declared surface origin (target origin plane).
            double depth = along - RestPlaneLocalOffset;
            if (double.IsNaN(depth) || double.IsInfinity(depth))
                return 0.0;
            if (depth < 0.0) depth = 0.0;
            if (depth > MaxTravelMeters) depth = MaxTravelMeters;
            return depth;
        }

        /// <summary>
        /// Local-frame coordinate of the travel origin plane along the
        /// press axis (the unpressed surface). Zero by default; callers
        /// with a recessed button declare the offset.
        /// </summary>
        public double RestPlaneLocalOffset { get; set; }
    }
}
