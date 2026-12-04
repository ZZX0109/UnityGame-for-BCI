// GLM-H08-110: one non-grasp action target — an object id plus the
// declared press finger count and an optional hand filter. The press
// path never requires grasp ownership; the object only needs to be a
// declared non-grasp target.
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

        public NonGraspActionTarget(int objectId, int requiredFingerCount, FingerContactHand? handFilter = null)
        {
            if (objectId <= 0)
                throw new ArgumentException("objectId must be positive", nameof(objectId));
            if (requiredFingerCount < 1 || requiredFingerCount > 10)
                throw new ArgumentException("requiredFingerCount must be 1..10", nameof(requiredFingerCount));
            ObjectId = objectId;
            RequiredFingerCount = requiredFingerCount;
            HandFilter = handFilter;
        }
    }
}
