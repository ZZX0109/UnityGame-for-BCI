using System;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// H12 event adapter for the integrated lab. It consumes decisions already
    /// emitted by VirtualHandHost; it does not segment frames, infer contacts,
    /// or own another contact state machine.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Fingertip Host Event Ingress")]
    [DisallowMultipleComponent]
    public sealed class FingertipFrameIngress : MonoBehaviour
    {
        public Transform board;

        private ulong lastSequence;
        private double lastEventTime = double.NegativeInfinity;

        public ulong LastSequence => lastSequence;

        /// <summary>
        /// Validates public Host event identity and maps its world point into
        /// the canonical board coordinates (u=x, v=z, n=y). The returned
        /// episode id is the accepted Host Down sequence.
        /// </summary>
        public bool TryMapHostEvent(in FingerContactEvent contact,
            out FingertipIdentity tip, out long episodeId,
            out Vector3 boardLogicalPoint, out string refusal)
        {
            tip = default;
            episodeId = 0;
            boardLogicalPoint = default;
            refusal = string.Empty;

            if (!Enum.IsDefined(typeof(FingerContactEventType), contact.Type))
                return Refuse("invalid_event_type", out refusal);
            if (contact.Hand != FingerContactHand.Left &&
                contact.Hand != FingerContactHand.Right)
                return Refuse("invalid_hand", out refusal);
            if ((uint)contact.Finger > (uint)FingerContactFinger.Little)
                return Refuse("invalid_finger", out refusal);
            if (contact.Sequence == 0 || contact.Sequence > long.MaxValue)
                return Refuse("invalid_or_unrepresentable_sequence", out refusal);
            if (contact.Sequence <= lastSequence)
                return Refuse("duplicate_or_stale_sequence", out refusal);
            if (!IsFinite(contact.Time) || contact.Time < lastEventTime)
                return Refuse("invalid_or_non_monotonic_time", out refusal);
            if (!IsFinite(contact.Point))
                return Refuse("non_finite_contact_point", out refusal);
            if (board == null)
                return Refuse("missing_keyboard_board", out refusal);
            Vector3 scale = board.lossyScale;
            if (Mathf.Abs(scale.x - 1f) > 1e-5f ||
                Mathf.Abs(scale.y - 1f) > 1e-5f ||
                Mathf.Abs(scale.z - 1f) > 1e-5f)
                return Refuse("unsupported_board_scale", out refusal);

            FingertipIdentity.HandSide side = contact.Hand == FingerContactHand.Left
                ? FingertipIdentity.HandSide.Left : FingertipIdentity.HandSide.Right;
            FingertipIdentity.Kind kind;
            switch (contact.Finger)
            {
                case FingerContactFinger.Thumb: kind = FingertipIdentity.Kind.Thumb; break;
                case FingerContactFinger.Index: kind = FingertipIdentity.Kind.Index; break;
                case FingerContactFinger.Middle: kind = FingertipIdentity.Kind.Middle; break;
                case FingerContactFinger.Ring: kind = FingertipIdentity.Kind.Ring; break;
                case FingerContactFinger.Little: kind = FingertipIdentity.Kind.Pinky; break;
                default: return Refuse("invalid_finger", out refusal);
            }

            Vector3 local = board.InverseTransformPoint(contact.Point);
            if (!IsFinite(local))
                return Refuse("non_finite_board_point", out refusal);

            tip = new FingertipIdentity(side, kind);
            episodeId = (long)contact.Sequence;
            boardLogicalPoint = new Vector3(local.x, local.z, local.y);
            lastSequence = contact.Sequence;
            lastEventTime = contact.Time;
            return true;
        }

        public void ResetSession()
        {
            lastSequence = 0;
            lastEventTime = double.NegativeInfinity;
        }

        private static bool Refuse(string reason, out string refusal)
        {
            refusal = reason;
            return false;
        }

        private static bool IsFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        private static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
