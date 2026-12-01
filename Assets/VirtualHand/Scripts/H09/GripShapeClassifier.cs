using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;

namespace Neuralife.VirtualHand.Interaction.Grasp
{
    /// <summary>
    /// Finger-driven grip shapes beyond the coordinator's three contact-set
    /// modes (rework r2 delta, H09-101): lateral pinch and fingers-only hook,
    /// classified FROM the accepted <see cref="BimanualGraspCoordinator"/>
    /// transitions. This layer owns no coordinator, no fixture catalog and no
    /// contact events — R17's Host-owned instances do.
    /// </summary>
    public enum GripShape
    {
        None = 0,
        /// <summary>Coordinator Pinch on a non-lateral target.</summary>
        PadPinch = 1,
        /// <summary>Coordinator Pinch whose target affordance is lateral.</summary>
        LateralPinch = 2,
        /// <summary>Coordinator Tripod.</summary>
        Tripod = 3,
        /// <summary>Coordinator Power (cylinder/block wrap).</summary>
        PowerWrap = 4,
        /// <summary>Fingers-only set (no thumb in the participating set).</summary>
        Hook = 5,
    }

    /// <summary>One grip-shape classification result with its trace.</summary>
    public struct GripShapeVerdict
    {
        public GripShape Shape;
        public int ObjectId;
        public FingerContactHand Hand;
        /// <summary>Participating finger count from the coordinator transition.</summary>
        public int FingerCount;
        /// <summary>True when the classification names a thumb-less hook.</summary>
        public bool IsHook;
    }

    /// <summary>
    /// H09-101 (rework r3): PARTIAL reusable infrastructure — finger-driven
    /// grip/hook classification over the Host-owned coordinator's
    /// transitions. Consumes authorized <see cref="GraspTransition"/>s
    /// read-only; emits verdicts; never emits contact events, never owns
    /// grasp authority, never mutates shared state. R17 fixture ids flow
    /// through unchanged.
    /// Deliberately out of scope (single Host integration owner's mandate):
    /// playable scene wiring, Host policy consumption and coordinator
    /// ownership. Submitted as a partial, reusable classification layer
    /// for that owner to adopt read-only.
    /// </summary>
    public sealed class GLMH09101GripClassifier
    {
        /// <summary>
        /// Classifies one acquired/maintained transition. A transition whose
        /// participating set has no thumb is a HOOK regardless of the
        /// coordinator's contact-set mode (the coordinator's GraspMode enum
        /// has no hook member; the classifier derives the physical shape).
        /// </summary>
        public GripShapeVerdict Classify(in GraspTransition t)
        {
            bool thumb = false;
            int count = 0;
            if (t.ParticipatingFingers != null)
                foreach (var f in t.ParticipatingFingers)
                {
                    count++;
                    if (f == FingerContactFinger.Thumb) thumb = true;
                }

            GripShape shape;
            if (count > 0 && !thumb)
                shape = GripShape.Hook;
            else
            {
                switch (t.Mode)
                {
                    case GraspMode.Pinch: shape = GripShape.PadPinch; break;
                    case GraspMode.Tripod: shape = GripShape.Tripod; break;
                    default: shape = GripShape.PowerWrap; break;
                }
            }

            var hand = t.HasOwner ? t.OwnerHand : (t.ReceiverHand ?? t.OwnerHand);
            return new GripShapeVerdict
            {
                Shape = shape, ObjectId = t.ObjectId, Hand = hand,
                FingerCount = count, IsHook = shape == GripShape.Hook,
            };
        }

        /// <summary>
        /// Classifies a whole batch of transitions (e.g. one coordinator
        /// consume call) in order.
        /// </summary>
        public List<GripShapeVerdict> ClassifyAll(IReadOnlyList<GraspTransition> transitions)
        {
            if (transitions == null) throw new ArgumentNullException(nameof(transitions));
            var result = new List<GripShapeVerdict>(transitions.Count);
            foreach (var t in transitions)
                if (t.Type == GraspTransitionType.GraspAcquired ||
                    t.Type == GraspTransitionType.GraspMaintained)
                    result.Add(Classify(t));
            return result;
        }
    }
}
