using System;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    /// <summary>Retargets measured joint poses onto the shared Elena palm and wrist skin.</summary>
    internal sealed class BareHandSkin
    {
        readonly Transform _mount;
        readonly Transform _trackingSpace;
        readonly bool _left;
        readonly float _bindPalmWidth;
        readonly Segment[] _segments = new Segment[15];
        readonly Pose[] _poses = new Pose[BareHandJointFrame.JointCount];
        bool _reported;

        struct Segment
        {
            public Transform Bone;
            public int Start;
            public int End;
            public Quaternion BindOffset;
        }

        internal BareHandSkin(Transform mount, bool left)
        {
            _mount = mount;
            _trackingSpace = mount.parent;
            _left = left;
            var bones = mount.GetComponentsInChildren<Transform>(true);
            _bindPalmWidth = Vector3.Distance(
                mount.InverseTransformPoint(FindBone(bones, XRHandJointID.IndexProximal).position),
                mount.InverseTransformPoint(FindBone(bones, XRHandJointID.LittleProximal).position));
            if (_bindPalmWidth < 0.001f)
                throw new InvalidOperationException("The hand skin has a degenerate palm.");

            int segment = 0;
            foreach (var finger in BareHandJointFrame.FingerStarts)
            {
                var proximal = finger == XRHandJointID.ThumbMetacarpal ? finger : finger + 1;
                for (int joint = 0; joint < 3; joint++)
                {
                    var id = proximal + joint;
                    Transform bone = FindBone(bones, id);
                    Transform next = FindBone(bones, id + 1);
                    Transform parent = bone.parent;
                    var direction = parent.InverseTransformVector(next.position - bone.position);
                    var dorsal = parent.InverseTransformVector(_mount.up);
                    if (!TryOrientation(direction, dorsal, out Quaternion bindFrame))
                        throw new InvalidOperationException("Degenerate hand skin segment " + id);
                    _segments[segment++] = new Segment
                    {
                        Bone = bone,
                        Start = id.ToIndex(),
                        End = (id + 1).ToIndex(),
                        BindOffset = Quaternion.Inverse(bindFrame) * bone.localRotation
                    };
                }
            }
        }

        internal static Transform FindBone(Transform[] bones, XRHandJointID id)
        {
            if (!HandJointRetargeter.TryFromOfficialXRJointId((int)id, out TrackedJoint joint))
                throw new ArgumentOutOfRangeException(nameof(id));
            string name = HandJointRetargeter.ElenaBoneName(joint);
            return Array.Find(bones, bone => bone.name == name)
                ?? throw new InvalidOperationException($"Hand skin is missing {id} ({name}).");
        }

        internal void Apply(BareHandJointFrame frame)
        {
            bool ready = ReadPose(frame, XRHandJointID.Wrist.ToIndex());
            foreach (var segment in _segments)
            {
                if (!ready || !ReadPose(frame, segment.Start) || !ReadPose(frame, segment.End) ||
                    (_poses[segment.End].position - _poses[segment.Start].position).sqrMagnitude < 1e-6f)
                {
                    SetVisible(false);
                    return;
                }
            }

            var wrist = _poses[XRHandJointID.Wrist.ToIndex()].position;
            var forward = _poses[XRHandJointID.MiddleProximal.ToIndex()].position - wrist;
            var across = _poses[XRHandJointID.LittleProximal.ToIndex()].position -
                         _poses[XRHandJointID.IndexProximal.ToIndex()].position;
            var dorsal = Vector3.Cross(forward, _left ? -across : across);
            if (!TryOrientation(forward, dorsal, out Quaternion palm))
            {
                SetVisible(false);
                return;
            }

            _mount.SetLocalPositionAndRotation(wrist, palm);
            _mount.localScale = Vector3.one * Mathf.Clamp(across.magnitude / _bindPalmWidth, 0.65f, 1.5f);
            foreach (var segment in _segments)
                ApplySegment(segment);

            SetVisible(true);
            if (!_reported)
            {
                _reported = true;
                Debug.Log($"[Bare Hand Freedom] {(_left ? "Left" : "Right")} skinned hand received a valid pose.");
            }
        }

        void ApplySegment(Segment segment)
        {
            Pose pose = _poses[segment.Start];
            Vector3 next = _poses[segment.End].position;
            Transform parent = segment.Bone.parent;
            // The full parent transform accounts for the reflected left-hand asset.
            Vector3 forward = parent.InverseTransformVector(_trackingSpace.TransformVector(next - pose.position));
            // XR Hands supplies the joint's dorsal axis in the tracking space.
            Vector3 up = parent.InverseTransformVector(_trackingSpace.TransformDirection(pose.rotation * Vector3.up));
            if (!TryOrientation(forward, up, out Quaternion jointFrame) &&
                !TryOrientation(forward, parent.InverseTransformVector(_mount.up), out jointFrame))
                jointFrame = Quaternion.LookRotation(forward);

            var localPosition = parent.InverseTransformPoint(_trackingSpace.TransformPoint(pose.position));
            segment.Bone.SetLocalPositionAndRotation(localPosition, jointFrame * segment.BindOffset);
        }

        bool ReadPose(BareHandJointFrame frame, int index) =>
            frame.TryGetJoint(XRHandJointIDUtility.FromIndex(index), out _poses[index]);

        void SetVisible(bool visible)
        {
            if (_mount.gameObject.activeSelf != visible)
                _mount.gameObject.SetActive(visible);
        }

        static bool TryOrientation(Vector3 forward, Vector3 up, out Quaternion rotation)
        {
            forward.Normalize();
            var dorsal = Vector3.ProjectOnPlane(up.normalized, forward);
            if (forward.sqrMagnitude < 0.99f || dorsal.sqrMagnitude < 1e-4f)
            {
                rotation = Quaternion.identity;
                return false;
            }

            rotation = Quaternion.LookRotation(forward, dorsal);
            return true;
        }
    }
}
