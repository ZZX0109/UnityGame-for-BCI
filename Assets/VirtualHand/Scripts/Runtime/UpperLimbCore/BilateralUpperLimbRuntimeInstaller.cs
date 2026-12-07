using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Installs the bilateral upper-limb controller onto an existing body and connects it
    /// to one existing hand host/router pair. This class never creates hand infrastructure.
    /// </summary>
    public static class BilateralUpperLimbRuntimeInstaller
    {
        const float UnitScaleTolerance = 0.0001f;

        /// <summary>
        /// Reuses the single pose controller, hand host and router in the supplied roots.
        /// Adds exactly one BilateralUpperLimbController to bodyRoot when none exists.
        /// All composition checks run before any object or serialized reference is changed.
        /// </summary>
        public static bool TryInstall(
            GameObject bodyRoot,
            GameObject handRigRoot,
            Transform trackingOrigin,
            out BilateralUpperLimbController controller,
            out string error)
        {
            controller = null;
            error = string.Empty;

            if (!bodyRoot)
                return Refuse("A body root is required.", out error);
            if (!handRigRoot)
                return Refuse("An existing hand-rig root is required.", out error);
            if (!trackingOrigin)
                return Refuse("A tracking origin is required.", out error);
            if (!HasUnitScale(trackingOrigin.lossyScale))
                return Refuse("The tracking origin must have finite unit world scale.", out error);

            FullBodyPoseController[] bodyControllers =
                bodyRoot.GetComponentsInChildren<FullBodyPoseController>(true);
            if (bodyControllers.Length != 1 || !bodyControllers[0])
                return Refuse(
                    "The body root must contain exactly one FullBodyPoseController; found " +
                    bodyControllers.Length + ".", out error);

            VirtualHandHost[] hosts = handRigRoot.GetComponentsInChildren<VirtualHandHost>(true);
            HandInputRouter[] routers = handRigRoot.GetComponentsInChildren<HandInputRouter>(true);
            if (hosts.Length != 1 || routers.Length != 1 || !hosts[0] || !routers[0])
                return Refuse(
                    "The hand-rig root must contain exactly one existing VirtualHandHost and " +
                    "one existing HandInputRouter; found " + hosts.Length + " host(s) and " +
                    routers.Length + " router(s).", out error);

            VirtualHandHost handHost = hosts[0];
            HandInputRouter inputRouter = routers[0];
            if (handHost.inputRouter && handHost.inputRouter != inputRouter)
                return Refuse("The existing host references a router outside the supplied hand rig.", out error);

            UpperLimbHandPoseProvider[] providers =
                handRigRoot.GetComponentsInChildren<UpperLimbHandPoseProvider>(true);
            if (providers.Length > 1 ||
                (providers.Length == 1 && providers[0].transform != handHost.transform))
                return Refuse(
                    "The hand rig has an ambiguous upper-limb pose provider; keep at most one " +
                    "provider on the existing host.", out error);

            BilateralUpperLimbController[] existingControllers =
                bodyRoot.GetComponentsInChildren<BilateralUpperLimbController>(true);
            if (existingControllers.Length > 1)
                return Refuse(
                    "The body root already contains multiple bilateral upper-limb controllers.",
                    out error);

            FullBodyPoseController bodyController = bodyControllers[0];
            Transform bodySpace = bodyController.bodySpace
                ? bodyController.bodySpace : bodyRoot.transform;
            BilateralUpperLimbController existing = existingControllers.Length == 1
                ? existingControllers[0] : null;
            if (existing && HasConflictingReference(existing.bodyController, bodyController))
                return Refuse("The existing controller is already bound to a different body pose controller.", out error);
            if (existing && HasConflictingReference(existing.handHost, handHost))
                return Refuse("The existing controller is already bound to a different hand host.", out error);
            if (existing && HasConflictingReference(existing.trackingOrigin, trackingOrigin))
                return Refuse("The existing controller is already bound to a different tracking origin.", out error);
            if (existing && HasConflictingReference(existing.bodySpace, bodySpace))
                return Refuse("The existing controller is already bound to a different body-space frame.", out error);

            // Mutations begin only after all dependencies and duplicate-authority checks pass.
            if (!handHost.inputRouter)
                handHost.inputRouter = inputRouter;
            controller = existing ? existing : bodyRoot.AddComponent<BilateralUpperLimbController>();
            if (!controller)
                return Refuse("Unity could not create the bilateral upper-limb controller.", out error);

            controller.bodyController = bodyController;
            controller.handHost = handHost;
            controller.trackingOrigin = trackingOrigin;
            controller.bodySpace = bodySpace;
            return true;
        }

        static bool HasConflictingReference(Object current, Object requested) =>
            current && current != requested;

        static bool HasUnitScale(Vector3 scale) =>
            IsFinite(scale.x) && IsFinite(scale.y) && IsFinite(scale.z) &&
            Mathf.Abs(scale.x - 1f) <= UnitScaleTolerance &&
            Mathf.Abs(scale.y - 1f) <= UnitScaleTolerance &&
            Mathf.Abs(scale.z - 1f) <= UnitScaleTolerance;

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static bool Refuse(string reason, out string error)
        {
            error = reason;
            return false;
        }
    }
}
