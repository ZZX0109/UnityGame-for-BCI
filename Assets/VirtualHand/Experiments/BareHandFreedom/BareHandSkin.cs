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
        readonly Segment[] _segments = new Segment[15];
        readonly Pose[] _poses = new Pose[BareHandJointFrame.JointCount];
        readonly float[] _fingerLengths;
        readonly float[] _fingerLengthSums;
        int _calibrationSamples;
        const int FingerCalibrationSamples = 12;
        bool _reported;

        struct Segment
        {
            public Transform Bone;
            public int Start;
            public int End;
            public Quaternion BindOffset;
        }

        internal BareHandSkin(Transform mount, bool left)
            : this(mount, mount.parent, mount.up, left)
        {
        }

        internal BareHandSkin(Transform mount, Transform trackingSpace, Vector3 bindUp, bool left,
                              bool fitTrackedFingers = false)
        {
            _mount = mount;
            _trackingSpace = trackingSpace;
            _left = left;
            if (fitTrackedFingers)
            {
                _fingerLengths = new float[5];
                _fingerLengthSums = new float[5];
            }
            var bones = mount.GetComponentsInChildren<Transform>(true);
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
                    if (_fingerLengths != null)
                        _fingerLengths[segment / 3] += Vector3.Distance(bone.position, next.position);
                    var dorsal = parent.InverseTransformVector(bindUp);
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
            if (!TryPrepare(frame, out Pose palm))
            {
                SetVisible(false);
                return;
            }

            _mount.SetLocalPositionAndRotation(palm.position, palm.rotation);
            ApplyPreparedFingers(_mount.up);
            SetVisible(true);
        }

        internal bool TryPrepare(BareHandJointFrame frame, out Pose palmPose)
        {
            palmPose = default;
            bool ready = ReadPose(frame, XRHandJointID.Wrist.ToIndex());
            foreach (var segment in _segments)
            {
                if (!ready || !ReadPose(frame, segment.Start) || !ReadPose(frame, segment.End) ||
                    (_poses[segment.End].position - _poses[segment.Start].position).sqrMagnitude < 1e-6f)
                {
                    return false;
                }
            }

            var wrist = _poses[XRHandJointID.Wrist.ToIndex()].position;
            var forward = _poses[XRHandJointID.MiddleProximal.ToIndex()].position - wrist;
            var across = _poses[XRHandJointID.LittleProximal.ToIndex()].position -
                         _poses[XRHandJointID.IndexProximal.ToIndex()].position;
            if (!TryPalmRotation(forward, across, _left, out Quaternion palm)) return false;
            palmPose = new Pose(wrist, palm);
            return true;
        }

        internal static bool TryPalmRotation(Vector3 forward, Vector3 across, bool left, out Quaternion palm) =>
            TryOrientation(forward, Vector3.Cross(forward, left ? -across : across), out palm);

        internal void ApplyPreparedFingers(Vector3 palmUp)
        {
            FitFingerLengths();
            foreach (var segment in _segments)
                ApplySegment(segment, palmUp);

            if (!_reported)
            {
                _reported = true;
                Debug.Log($"[Bare Hand Freedom] {(_left ? "Left" : "Right")} skinned hand received a valid pose.");
            }
        }

        void FitFingerLengths()
        {
            if (_fingerLengths == null || _calibrationSamples >= FingerCalibrationSamples) return;
            _calibrationSamples++;
            for (int finger = 0; finger < _fingerLengths.Length; finger++)
            {
                int start = finger * 3;
                for (int i = start; i < start + 3; i++)
                {
                    Segment joint = _segments[i];
                    _fingerLengthSums[finger] += _trackingSpace.TransformVector(
                        _poses[joint.End].position - _poses[joint.Start].position).magnitude;
                }
                if (_calibrationSamples != FingerCalibrationSamples) continue;
                float ratio = _fingerLengthSums[finger] / (FingerCalibrationSamples * _fingerLengths[finger]);
                if (ratio >= 0.5f && ratio <= 1.5f)
                    _segments[start].Bone.localScale *= ratio;
            }
        }

        void ApplySegment(Segment segment, Vector3 palmUp)
        {
            Pose pose = _poses[segment.Start];
            Vector3 next = _poses[segment.End].position;
            Transform parent = segment.Bone.parent;
            // The full parent transform accounts for the reflected left-hand asset.
            Vector3 forward = parent.InverseTransformVector(_trackingSpace.TransformVector(next - pose.position));
            // XR Hands supplies the joint's dorsal axis in the tracking space.
            Vector3 up = parent.InverseTransformVector(_trackingSpace.TransformDirection(pose.rotation * Vector3.up));
            if (!TryOrientation(forward, up, out Quaternion jointFrame) &&
                !TryOrientation(forward, parent.InverseTransformVector(palmUp), out jointFrame))
                jointFrame = Quaternion.LookRotation(forward);

            // Preserve the authored joint offsets and proportions of the released model.
            segment.Bone.localRotation = jointFrame * segment.BindOffset;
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
