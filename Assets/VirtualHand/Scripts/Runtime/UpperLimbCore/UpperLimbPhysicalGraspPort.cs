using System;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    public enum UpperLimbPhysicalBindingRefusal
    {
        None = 0,
        InvalidObjectId = 1,
        ExecutorNotConfigured = 2,
        ExecutorDisabled = 3,
        NoActiveBinding = 4,
        InvalidBinding = 5
    }

    /// <summary>
    /// Read-only copy of the existing physical executor's authoritative object
    /// binding. World-space positions use metres; this type owns no physics state.
    /// </summary>
    [Serializable]
    public struct UpperLimbPhysicalBindingSample
    {
        public int schemaVersion;
        public int objectId;
        public FingerContactHand ownerHand;
        public string graspMode;
        public ulong bindingGeneration;
        public ulong lastCommandSequence;
        public ulong lastTransitionSequence;
        public long sourceEpoch;
        public long sourceRevision;
        public double anchorTimestampS;
        public Vector3 palmRelativePositionM;
        public Quaternion palmRelativeRotationXyzw;
        public Vector3 desiredWorldPositionM;
        public Quaternion desiredWorldRotationXyzw;
        public Vector3 actualWorldPositionM;
        public Quaternion actualWorldRotationXyzw;
        public float positionErrorM;
        public float angularErrorDeg;
        public float slipM;
        public bool hasPendingRelativeTarget;
    }

    /// <summary>
    /// Integration seam from upper-limb task code to the existing
    /// PhysicalGraspExecutor. It only reads snapshots; ownership, handover,
    /// contact, and object motion remain with the existing chain.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UpperLimbPhysicalGraspPort : MonoBehaviour
    {
        [Tooltip("Assign the PhysicalGraspExecutor already owned by the accepted grasp scene. Do not create a second executor.")]
        public PhysicalGraspExecutor executor;

        public string ConnectionStatus
        {
            get
            {
                if (!executor) return "未连接现有 PhysicalGraspExecutor";
                if (!executor.isActiveAndEnabled) return "现有 PhysicalGraspExecutor 未启用";
                if (executor.ActiveBindingCount == 0) return "物理链已连接；当前没有有效抓握绑定";
                return "物理链已连接；可读取权威抓握绑定";
            }
        }

        public bool TryReadBinding(int objectId,
            out UpperLimbPhysicalBindingSample sample,
            out UpperLimbPhysicalBindingRefusal refusal)
        {
            sample = default;
            refusal = UpperLimbPhysicalBindingRefusal.None;
            if (objectId <= 0)
            {
                refusal = UpperLimbPhysicalBindingRefusal.InvalidObjectId;
                return false;
            }
            if (!executor)
            {
                refusal = UpperLimbPhysicalBindingRefusal.ExecutorNotConfigured;
                return false;
            }
            if (!executor.isActiveAndEnabled)
            {
                refusal = UpperLimbPhysicalBindingRefusal.ExecutorDisabled;
                return false;
            }
            if (!executor.TryGetBinding(objectId, out PhysicalGraspBindingSnapshot binding))
            {
                refusal = UpperLimbPhysicalBindingRefusal.NoActiveBinding;
                return false;
            }
            return TryMapBindingSnapshot(objectId, binding, out sample, out refusal);
        }

        public static bool TryMapBindingSnapshot(int requestedObjectId,
            PhysicalGraspBindingSnapshot binding,
            out UpperLimbPhysicalBindingSample sample,
            out UpperLimbPhysicalBindingRefusal refusal)
        {
            sample = default;
            refusal = UpperLimbPhysicalBindingRefusal.InvalidBinding;
            if (requestedObjectId <= 0)
            {
                refusal = UpperLimbPhysicalBindingRefusal.InvalidObjectId;
                return false;
            }
            if (!binding.Valid || binding.ObjectId != requestedObjectId ||
                !Enum.IsDefined(typeof(FingerContactHand), binding.OwnerHand) ||
                !Finite(binding.AnchorTimestampS) || binding.AnchorTimestampS < 0d ||
                !Finite(binding.PalmRelativePositionM) ||
                !ValidRotation(binding.PalmRelativeRotationXyzw) ||
                !Finite(binding.DesiredWorldPositionM) ||
                !ValidRotation(binding.DesiredWorldRotationXyzw) ||
                !Finite(binding.ActualWorldPositionM) ||
                !ValidRotation(binding.ActualWorldRotationXyzw) ||
                !Finite(binding.PositionErrorM) || binding.PositionErrorM < 0f ||
                !Finite(binding.AngularErrorDeg) || binding.AngularErrorDeg < 0f ||
                !Finite(binding.SlipM) || binding.SlipM < 0f)
                return false;

            sample = new UpperLimbPhysicalBindingSample
            {
                schemaVersion = 1,
                objectId = binding.ObjectId,
                ownerHand = binding.OwnerHand,
                graspMode = binding.Mode.ToString(),
                bindingGeneration = binding.BindingGeneration,
                lastCommandSequence = binding.LastCommandSequence,
                lastTransitionSequence = binding.LastTransitionSequence,
                sourceEpoch = binding.SourceEpoch,
                sourceRevision = binding.SourceRevision,
                anchorTimestampS = binding.AnchorTimestampS,
                palmRelativePositionM = binding.PalmRelativePositionM,
                palmRelativeRotationXyzw = binding.PalmRelativeRotationXyzw,
                desiredWorldPositionM = binding.DesiredWorldPositionM,
                desiredWorldRotationXyzw = binding.DesiredWorldRotationXyzw,
                actualWorldPositionM = binding.ActualWorldPositionM,
                actualWorldRotationXyzw = binding.ActualWorldRotationXyzw,
                positionErrorM = binding.PositionErrorM,
                angularErrorDeg = binding.AngularErrorDeg,
                slipM = binding.SlipM,
                hasPendingRelativeTarget = binding.HasPendingRelativeTarget
            };
            refusal = UpperLimbPhysicalBindingRefusal.None;
            return true;
        }

        static bool ValidRotation(Quaternion value) =>
            Finite(value.x) && Finite(value.y) && Finite(value.z) &&
            Finite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;

        static bool Finite(Vector3 value) =>
            Finite(value.x) && Finite(value.y) && Finite(value.z);

        static bool Finite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        static bool Finite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
