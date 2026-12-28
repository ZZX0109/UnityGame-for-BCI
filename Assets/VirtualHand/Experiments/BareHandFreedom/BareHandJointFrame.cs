using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.XR.Hands;

[assembly: InternalsVisibleTo("Neuralife.VirtualHand.BareHandFreedom.Tests")]

namespace Neuralife.VirtualHand
{
    internal sealed class BareHandJointFrame
    {
        internal static readonly int JointCount = XRHandJointID.EndMarker.ToIndex();
        internal static readonly XRHandJointID[] FingerStarts =
        {
            XRHandJointID.ThumbMetacarpal, XRHandJointID.IndexMetacarpal,
            XRHandJointID.MiddleMetacarpal, XRHandJointID.RingMetacarpal,
            XRHandJointID.LittleMetacarpal
        };

        internal struct FingerAngles
        {
            public float Base;
            public float Middle;
            public float Distal;
            public float Spread;
        }

        readonly Pose[] _poses = new Pose[JointCount];
        readonly bool[] _valid = new bool[JointCount];
        internal readonly float[] Radius = new float[JointCount];
        internal readonly int[] TrackingState = new int[JointCount];
        internal int ReceivedFrame { get; private set; } = -1;
        double _updatedAt = double.NegativeInfinity;

        internal int ValidJointCount { get; private set; }
        internal double UpdatedAt => _updatedAt;
        internal bool IsTracked => _valid[XRHandJointID.Wrist.ToIndex()];

        // XR callbacks can replace a partial frame before the consumer
        // polls. Preserve the interruption without retaining a stale pose.
        internal long Interruptions { get; private set; }

        internal void BeginFrame(double timestamp)
        {
            if (ReceivedFrame >= 0 && ValidJointCount != JointCount) Interruptions++;
            ResetSamples();
            _updatedAt = timestamp;
            ReceivedFrame = Time.frameCount;
        }

        internal void Clear()
        {
            if (ReceivedFrame >= 0) Interruptions++;
            ResetSamples();
        }

        void ResetSamples()
        {
            Array.Clear(_valid, 0, _valid.Length);
            Array.Clear(Radius, 0, Radius.Length);
            Array.Clear(TrackingState, 0, TrackingState.Length);
            ReceivedFrame = -1;
            _updatedAt = double.NegativeInfinity;
            ValidJointCount = 0;
        }

        internal void Expire(double now, double maxAge)
        {
            double age = now - _updatedAt;
            if (age < 0d || age > maxAge)
                Clear();
        }

        internal void SetJoint(XRHandJointID joint, Pose pose)
        {
            int i = joint.ToIndex();
            if (i < 0 || i >= JointCount || !IsFinite(pose.position))
                return;

            float rotationLength = Quaternion.Dot(pose.rotation, pose.rotation);
            if (float.IsNaN(rotationLength) || float.IsInfinity(rotationLength) || rotationLength < 1e-8f)
                return;

            if (!_valid[i]) ValidJointCount++;
            _valid[i] = true;
            _poses[i] = new Pose(pose.position, Quaternion.Normalize(pose.rotation));
        }

        internal bool TryGetJoint(XRHandJointID joint, out Pose pose)
        {
            int i = joint.ToIndex();
            if (i >= 0 && i < JointCount && _valid[i])
            {
                pose = _poses[i];
                return true;
            }

            pose = default;
            return false;
        }

        internal FingerAngles GetFingerAngles(int finger)
        {
            var first = FingerStarts[finger];
            var second = first + 1;
            var third = first + 2;
            var fourth = first + 3;
            return new FingerAngles
            {
                Base = finger == 0
                    ? Bend(XRHandJointID.Wrist, first, second)
                    : KnuckleFlexion(first, second, third),
                Middle = finger == 0 ? Bend(first, second, third) : Bend(second, third, fourth),
                Distal = finger == 0 ? Bend(second, third, fourth) : Bend(third, fourth, first + 4),
                Spread = finger == 0 ? Spread(first, second) : Spread(second, third)
            };
        }

        internal float PinchDistanceM =>
            TryGetJoint(XRHandJointID.ThumbTip, out Pose thumb) &&
            TryGetJoint(XRHandJointID.IndexTip, out Pose index)
                ? Vector3.Distance(thumb.position, index.position) : float.NaN;

        internal HandGestureType Classify(bool holdPinch)
        {
            if (!IsTracked) return HandGestureType.None;

            FingerAngles index = GetFingerAngles(1);
            FingerAngles middle = GetFingerAngles(2);
            FingerAngles ring = GetFingerAngles(3);
            FingerAngles little = GetFingerAngles(4);
            bool otherFingersCurled = IsCurled(middle) && IsCurled(ring) && IsCurled(little);
            if (otherFingersCurled && IsCurled(index)) return HandGestureType.Fist;

            if (TryVector(XRHandJointID.IndexProximal, XRHandJointID.LittleProximal, out Vector3 width) &&
                PinchDistanceM <= width.magnitude * (holdPinch ? 0.38f : 0.28f))
                return HandGestureType.Pinch;

            if (otherFingersCurled && IsStraight(index)) return HandGestureType.Point;
            if (IsStraight(index) && IsStraight(middle) && IsStraight(ring) && IsStraight(little))
                return HandGestureType.Open;

            return HandGestureType.None;
        }

        static bool IsStraight(FingerAngles angles) => angles.Base <= 30f && angles.Middle <= 30f;
        static bool IsCurled(FingerAngles angles) => angles.Middle >= 45f && angles.Base + angles.Middle >= 70f;

        float Bend(XRHandJointID previous, XRHandJointID joint, XRHandJointID next)
        {
            return TryVector(previous, joint, out Vector3 incoming) &&
                TryVector(joint, next, out Vector3 outgoing)
                ? Vector3.Angle(incoming, outgoing) : float.NaN;
        }

        // Difference of elevation above the palm plane. Pure lateral splay
        // has no flexion component even with a non-parallel metacarpal.
        float KnuckleFlexion(XRHandJointID previous, XRHandJointID joint, XRHandJointID next)
        {
            if (!TryVector(XRHandJointID.Wrist, XRHandJointID.MiddleProximal, out Vector3 forward) ||
                !TryVector(XRHandJointID.IndexProximal, XRHandJointID.LittleProximal, out Vector3 across))
                return Bend(previous, joint, next);
            Vector3 normal = Vector3.Cross(forward, across).normalized;
            if (normal.sqrMagnitude < .99f) return Bend(previous, joint, next);
            if (!TryVector(previous, joint, out Vector3 incoming) || !TryVector(joint, next, out Vector3 outgoing))
                return float.NaN;
            float Elevation(Vector3 v) => Mathf.Asin(Mathf.Clamp(Vector3.Dot(v.normalized, normal), -1, 1));
            return Mathf.Abs(Elevation(outgoing) - Elevation(incoming)) * Mathf.Rad2Deg;
        }

        float Spread(XRHandJointID start, XRHandJointID end)
        {
            if (!TryVector(XRHandJointID.Wrist, XRHandJointID.MiddleProximal, out Vector3 palmForward) ||
                !TryVector(XRHandJointID.LittleProximal, XRHandJointID.IndexProximal, out Vector3 palmWidth) ||
                !TryVector(start, end, out Vector3 finger))
                return float.NaN;

            Vector3 normal = Vector3.Cross(palmForward.normalized, palmWidth.normalized);
            if (normal.sqrMagnitude < 1e-6f) return float.NaN;
            Vector3 projected = Vector3.ProjectOnPlane(finger, normal);
            return projected.sqrMagnitude > 1e-10f
                ? Vector3.SignedAngle(palmForward, projected, normal) : float.NaN;
        }

        bool TryVector(XRHandJointID from, XRHandJointID to, out Vector3 vector)
        {
            if (TryGetJoint(from, out Pose a) && TryGetJoint(to, out Pose b))
            {
                vector = b.position - a.position;
                return vector.sqrMagnitude > 1e-10f;
            }

            vector = default;
            return false;
        }

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }
}
