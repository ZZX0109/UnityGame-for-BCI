using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// One joint of the public 26-object canonical payload (GLM-H02-021).
    /// The payload is indexed id-1, so object i must carry official ID i+1
    /// (Wrist=1 ... LittleTip=26). Sentinels (Invalid=0, EndMarker=27) are
    /// never valid payload members.
    /// </summary>
    public sealed class PublicJointSample
    {
        public TrackedJoint Id { get; }
        public Pose Value { get; }
        public bool Valid { get; }
        /// <summary>Per-joint provenance, carried verbatim across the bridge.</summary>
        public string Provenance { get; }

        public PublicJointSample(TrackedJoint id, Pose value, bool valid, string provenance)
        {
            Id = id;
            Value = value;
            Valid = valid;
            Provenance = provenance;
        }
    }

    /// <summary>Typed bridge verdict: Ok or refused with a precise code.</summary>
    public readonly struct LayoutBridgeResult
    {
        public bool Ok { get; }
        public string Code { get; }
        public string Detail { get; }

        public static readonly LayoutBridgeResult Success = new LayoutBridgeResult(true, "OK", null);

        private LayoutBridgeResult(bool ok, string code, string detail)
        {
            Ok = ok;
            Code = code;
            Detail = detail;
        }

        public static LayoutBridgeResult Fail(string code, string detail) => new LayoutBridgeResult(false, code, detail);
    }

    /// <summary>
    /// Explicit, bounds-safe adapter between the public 26-joint payload
    /// (index = id-1, official XR Hands IDs 1..26) and the legacy enum-indexed
    /// 27-slot layout consumed by <see cref="HandJointRetargeter"/> paths
    /// (slot i holds TrackedJoint value i; slot 0 is the Invalid sentinel and
    /// must stay empty; EndMarker=27 sits outside storage).
    ///
    /// Direct array reuse across the boundary silently shifts Wrist/Palm and
    /// drops LittleTip — every crossing goes through this bridge, which:
    /// - validates the canonical ID sequence (no duplicates, no gaps, no
    ///   sentinels, LittleTip present);
    /// - rejects a non-empty slot 0 and any slot whose content contradicts its
    ///   enum position (the legacy Palm=1/Wrist=2 mutation);
    /// - deep-copies samples into fresh objects so source and target never
    ///   alias, and refuses an aliased source/destination pair outright.
    /// </summary>
    public static class JointLayoutBridge
    {
        public const int PublicCount = 26;
        public const int LegacySlotCount = 27;

        /// <summary>
        /// Validate the canonical public payload: exactly 26 objects, object i
        /// carrying official ID i+1, all IDs real joints 1..26.
        /// </summary>
        public static LayoutBridgeResult ValidatePayload(PublicJointSample[] payload)
        {
            if (payload == null || payload.Length != PublicCount)
                return LayoutBridgeResult.Fail("PAYLOAD_LENGTH",
                    $"expected exactly {PublicCount} objects, got {payload?.Length ?? 0}");

            for (int i = 0; i < PublicCount; i++)
            {
                var sample = payload[i];
                if (sample == null)
                    return LayoutBridgeResult.Fail("MISSING_JOINT", $"payload slot {i} (id {i + 1}) is null");

                int id = (int)sample.Id;
                if (id == 0 || id == (int)TrackedJoint.EndMarker)
                    return LayoutBridgeResult.Fail("SENTINEL_ID",
                        $"slot {i} carries sentinel id {id}; only real joints 1..26 may be serialized");
                if (id != i + 1)
                    return LayoutBridgeResult.Fail("ID_MISMATCH",
                        $"payload slot {i} must carry id {i + 1} but carries {id}");
            }
            return LayoutBridgeResult.Success;
        }

        /// <summary>
        /// Public payload -> legacy 27-slot table. Deep-copies every sample;
        /// slot 0 stays untouched empty. <paramref name="legacySlots"/> must be
        /// a distinct 27-element array (aliasing is refused).
        /// </summary>
        public static LayoutBridgeResult ToLegacySlots(PublicJointSample[] payload, PublicJointSample[] legacySlots)
            => ToLegacySlotsCore(payload, legacySlots, null);

        /// <summary>
        /// Public payload -> legacy snapshot, replacing valid samples' poses
        /// from a 27-slot ID-indexed buffer. Invalid samples keep their source
        /// pose. The standard payload validation, alias refusal and deep-copy
        /// semantics are shared with <see cref="ToLegacySlots"/>.
        /// </summary>
        internal static LayoutBridgeResult ToLegacySlotsWithPoseOverrides(
            PublicJointSample[] payload, PublicJointSample[] legacySlots,
            Pose[] posesByLegacyId)
        {
            if (posesByLegacyId == null || posesByLegacyId.Length != LegacySlotCount)
                return LayoutBridgeResult.Fail("POSES_LENGTH",
                    $"pose overrides must have exactly {LegacySlotCount} slots, got {posesByLegacyId?.Length ?? 0}");
            return ToLegacySlotsCore(payload, legacySlots, posesByLegacyId);
        }

        static LayoutBridgeResult ToLegacySlotsCore(
            PublicJointSample[] payload, PublicJointSample[] legacySlots,
            Pose[] posesByLegacyId)
        {
            if (legacySlots == null || legacySlots.Length != LegacySlotCount)
                return LayoutBridgeResult.Fail("SLOTS_LENGTH",
                    $"legacy table must have exactly {LegacySlotCount} slots, got {legacySlots?.Length ?? 0}");
            if (ReferenceEquals(payload, legacySlots))
                return LayoutBridgeResult.Fail("ALIAS", "source and destination are the same array");

            var check = ValidatePayload(payload);
            if (!check.Ok)
                return check;

            Array.Clear(legacySlots, 0, LegacySlotCount);
            for (int id = 1; id <= PublicCount; id++)
            {
                var sample = payload[id - 1];
                legacySlots[id] = posesByLegacyId != null && sample.Valid
                    ? Copy(sample, posesByLegacyId[id])
                    : Copy(sample);
            }
            return LayoutBridgeResult.Success;
        }

        /// <summary>
        /// Legacy 27-slot table -> public payload. Slot 0 must be empty, every
        /// populated slot 1..26 must carry the joint its enum position names
        /// (a slot holding the neighbour's joint is the legacy Palm=1/Wrist=2
        /// mutation and is refused, never reinterpreted), and the output is a
        /// fresh deep-copied 26-object array in canonical id-1 order.
        /// </summary>
        public static LayoutBridgeResult ToPublicPayload(PublicJointSample[] legacySlots, PublicJointSample[] payload)
        {
            if (legacySlots == null || legacySlots.Length != LegacySlotCount)
                return LayoutBridgeResult.Fail("SLOTS_LENGTH",
                    $"legacy table must have exactly {LegacySlotCount} slots, got {legacySlots?.Length ?? 0}");
            if (payload == null || payload.Length != PublicCount)
                return LayoutBridgeResult.Fail("PAYLOAD_LENGTH",
                    $"payload must have exactly {PublicCount} objects, got {payload?.Length ?? 0}");
            if (ReferenceEquals(payload, legacySlots))
                return LayoutBridgeResult.Fail("ALIAS", "source and destination are the same array");

            if (legacySlots[0] != null)
                return LayoutBridgeResult.Fail("SLOT0", "legacy slot 0 is the Invalid sentinel and must stay empty");

            // Atomicity: validate EVERY slot before writing anything into the
            // destination, so a late failure leaves the payload untouched.
            for (int slot = 1; slot <= PublicCount; slot++)
            {
                var sample = legacySlots[slot];
                if (sample == null)
                    return LayoutBridgeResult.Fail("MISSING_JOINT",
                        $"slot {slot} ({(TrackedJoint)slot}) is empty; LittleTip must not be dropped");

                int id = (int)sample.Id;
                if (id == 0 || id == (int)TrackedJoint.EndMarker)
                    return LayoutBridgeResult.Fail("SENTINEL_ID", $"slot {slot} carries sentinel id {id}");
                if (id != slot)
                    return LayoutBridgeResult.Fail("LAYOUT_MISMATCH",
                        $"slot {slot} holds id {id} — the legacy Palm=1/Wrist=2 layout must not be reinterpreted as official");
            }

            // All checks passed: only now copy.
            for (int slot = 1; slot <= PublicCount; slot++)
                payload[slot - 1] = Copy(legacySlots[slot]);
            return LayoutBridgeResult.Success;
        }

        private static PublicJointSample Copy(PublicJointSample sample)
            => new PublicJointSample(sample.Id, sample.Value, sample.Valid, sample.Provenance);

        private static PublicJointSample Copy(PublicJointSample sample, Pose pose)
            => new PublicJointSample(sample.Id, pose, sample.Valid, sample.Provenance);
    }
}
