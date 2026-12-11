using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    /// <summary>Places the released full arm rig from head pose and optically tracked hands.</summary>
    public sealed class BareHandDualArmRig : MonoBehaviour
    {
        [SerializeField] Transform head;
        [SerializeField] Transform trackingSpace;
        [SerializeField] FullBodyPoseController body;
        [SerializeField] UpperLimbForearmSkinTwist forearmTwist;

        Arm _left;
        Arm _right;
        Mesh _leftProximal;
        Mesh _rightProximal;
        Vector3 _eyeOffset;
        Quaternion _bodyYaw = Quaternion.identity;

        public void Configure(Transform headset, Transform space, FullBodyPoseController releasedBody,
                              UpperLimbForearmSkinTwist twist)
        {
            head = headset;
            trackingSpace = space;
            body = releasedBody;
            forearmTwist = twist;
        }

        internal void Apply(BareHandJointFrame left, BareHandJointFrame right)
        {
            if (_left == null) Bind();

            Vector3 facing = Vector3.ProjectOnPlane(
                trackingSpace.InverseTransformDirection(head.forward), Vector3.up);
            if (facing.sqrMagnitude > 0.04f) _bodyYaw = Quaternion.LookRotation(facing, Vector3.up);
            Vector3 eye = trackingSpace.InverseTransformPoint(head.position);
            transform.SetLocalPositionAndRotation(eye - _bodyYaw * _eyeOffset, _bodyYaw);

            _left.Apply(left);
            _right.Apply(right);
        }

        [Serializable]
        sealed class ContactFrame
        {
            public int frame;
            public double time;
            public string side;
            public Pose head;
            public bool[] valid;
            public Pose[] tracked;
            public Pose[] model;
            public bool modelVisible;
        }

        internal void WriteContactFrame(System.IO.TextWriter writer, BareHandJointFrame left,
                                        BareHandJointFrame right, double time)
        {
            var headPose = new Pose(trackingSpace.InverseTransformPoint(head.position),
                Quaternion.Inverse(trackingSpace.rotation) * head.rotation);
            _left.WriteContactFrame(writer, left, headPose, time);
            _right.WriteContactFrame(writer, right, headPose, time);
        }

        void Bind()
        {
            if (!forearmTwist.IsBound)
                throw new InvalidOperationException("The released forearm twist skin did not bind.");

            Vector3 shoulders = (body.leftUpperArm.position + body.rightUpperArm.position) * 0.5f;
            // The rig's estimated eye is above and ahead of its shoulder midpoint.
            Vector3 eye = shoulders + transform.up * 0.24f + transform.forward * 0.085f;
            _eyeOffset = Vector3.Scale(transform.InverseTransformPoint(eye), transform.localScale);

            var proximal = forearmTwist.proximalSkin;
            Mesh source = proximal.sharedMesh;
            Transform[] bones = proximal.bones;
            Matrix4x4[] binds = source.bindposes;
            Vector3 leftShoulder = binds[Array.IndexOf(bones, body.leftUpperArm)].inverse.MultiplyPoint3x4(Vector3.zero);
            Vector3 rightShoulder = binds[Array.IndexOf(bones, body.rightUpperArm)].inverse.MultiplyPoint3x4(Vector3.zero);
            Vector3 center = (leftShoulder + rightShoulder) * 0.5f;
            Vector3 across = rightShoulder - leftShoulder;

            // Keep the published vertex, material and skinning data. Separate the two index lists
            // so a wrist leaving the cameras' view hides only the matching arm.
            _leftProximal = Instantiate(source);
            _rightProximal = Instantiate(source);
            Vector3[] vertices = source.vertices;
            int leftCount = 0;
            int rightCount = 0;
            for (int submesh = 0; submesh < source.subMeshCount; submesh++)
            {
                int[] triangles = source.GetTriangles(submesh);
                var leftIndices = new List<int>();
                var rightIndices = new List<int>();
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    Vector3 point = (vertices[triangles[i]] + vertices[triangles[i + 1]] + vertices[triangles[i + 2]]) / 3f;
                    var side = Vector3.Dot(point - center, across) < 0f ? leftIndices : rightIndices;
                    side.Add(triangles[i]);
                    side.Add(triangles[i + 1]);
                    side.Add(triangles[i + 2]);
                }
                _leftProximal.SetTriangles(leftIndices, submesh, false);
                _rightProximal.SetTriangles(rightIndices, submesh, false);
                leftCount += leftIndices.Count;
                rightCount += rightIndices.Count;
            }
            if (leftCount == 0 || rightCount == 0)
                throw new InvalidOperationException("The release mesh must contain both arms.");

            _left = new Arm(transform, trackingSpace, forearmTwist, body.leftUpperArm, body.leftElbow,
                            body.leftWrist, AddArmRenderer(proximal, _leftProximal, "Left upper arm skin"), true);
            _right = new Arm(transform, trackingSpace, forearmTwist, body.rightUpperArm, body.rightElbow,
                             body.rightWrist, AddArmRenderer(proximal, _rightProximal, "Right upper arm skin"), false);
            Debug.Log("[Game04 Dual Arms] Released bilateral skin bound to the tracking rig.");
        }

        static SkinnedMeshRenderer AddArmRenderer(SkinnedMeshRenderer source, Mesh mesh, string objectName)
        {
            var surface = new GameObject(objectName).AddComponent<SkinnedMeshRenderer>();
            surface.transform.SetParent(source.transform, false);
            surface.sharedMesh = mesh;
            surface.bones = source.bones;
            surface.rootBone = source.rootBone;
            surface.sharedMaterials = source.sharedMaterials;
            surface.localBounds = source.localBounds;
            surface.quality = source.quality;
            surface.updateWhenOffscreen = true;
            surface.enabled = false;
            return surface;
        }

        void OnDestroy()
        {
            if (_leftProximal) Destroy(_leftProximal);
            if (_rightProximal) Destroy(_rightProximal);
        }

        sealed class Arm
        {
            readonly Transform _rig, _space, _shoulder, _elbow, _wrist;
            readonly UpperLimbForearmSkinTwist _twist;
            readonly SeatedHandSide _side;
            readonly BareHandSkin _fingers;
            Transform[] _contactJoints;
            readonly SkinnedMeshRenderer _upperSkin, _forearmSkin, _palmSkin;
            readonly Quaternion _upperOffset, _forearmOffset, _wristInElbow, _wristInPalm;
            readonly Vector3 _palmInWrist, _pole;
            readonly float _upperLength, _forearmLength;
            Vector3 _bendNormal;
            Vector3 _previousElbow;
            float _roll;
            bool _hasPreviousElbow;
            bool _visible;
            bool _reported;

            internal Arm(Transform rig, Transform space, UpperLimbForearmSkinTwist twist, Transform shoulder,
                         Transform elbow, Transform wrist, SkinnedMeshRenderer upperSkin, bool left)
            {
                _rig = rig;
                _space = space;
                _twist = twist;
                _side = left ? SeatedHandSide.Left : SeatedHandSide.Right;
                _shoulder = shoulder;
                _elbow = elbow;
                _wrist = wrist;
                _upperSkin = upperSkin;
                _forearmSkin = left ? twist.leftForearmSkin : twist.rightForearmSkin;
                var wristBend = _forearmSkin.GetComponent<UpperLimbWristSkinBend>();
                if (!wristBend || !wristBend.IsBound)
                    throw new InvalidOperationException("The published wrist skin did not bind on " + _side + ".");

                var hand = wrist.GetComponentInChildren<HandRigDriver>();
                _palmSkin = hand.GetComponentInChildren<SkinnedMeshRenderer>();
                var bones = hand.GetComponentsInChildren<Transform>(true);
                var palm = BareHandSkin.FindBone(bones, XRHandJointID.Wrist);
                var middle = BareHandSkin.FindBone(bones, XRHandJointID.MiddleProximal);
                var index = BareHandSkin.FindBone(bones, XRHandJointID.IndexProximal);
                var little = BareHandSkin.FindBone(bones, XRHandJointID.LittleProximal);
                if (!BareHandSkin.TryPalmRotation(middle.position - palm.position, little.position - index.position,
                                                  left, out Quaternion palmRotation))
                    throw new InvalidOperationException("The released hand has a degenerate palm.");
                _fingers = new BareHandSkin(hand.transform, space, palmRotation * Vector3.up, left,
                    fitTrackedFingers: true);
                _wristInPalm = Quaternion.Inverse(palmRotation) * wrist.rotation;
                _palmInWrist = Quaternion.Inverse(wrist.rotation) * (palm.position - wrist.position);

                Vector3 upper = elbow.position - shoulder.position;
                Vector3 lower = wrist.position - elbow.position;
                _upperLength = upper.magnitude;
                _forearmLength = lower.magnitude;
                Vector3 normal = Vector3.Cross(upper, lower).normalized;
                if (normal.sqrMagnitude < 0.5f) normal = Vector3.Cross(upper, rig.forward).normalized;
                _bendNormal = rig.InverseTransformDirection(normal);
                _upperOffset = Quaternion.Inverse(Quaternion.LookRotation(upper, normal)) * shoulder.rotation;
                _forearmOffset = Quaternion.Inverse(Quaternion.LookRotation(lower, normal)) * elbow.rotation;
                _wristInElbow = Quaternion.Inverse(elbow.rotation) * wrist.rotation;
                _pole = new Vector3(left ? -0.34f : 0.34f, -1f, -0.18f);
            }

            internal void Apply(BareHandJointFrame frame)
            {
                if (!_fingers.TryPrepare(frame, out Pose palm))
                {
                    SetVisible(false);
                    _hasPreviousElbow = false;
                    return;
                }

                Quaternion palmWorld = _space.rotation * palm.rotation;
                Quaternion wristRotation = palmWorld * _wristInPalm;
                Vector3 wristTarget = _space.TransformPoint(palm.position) - wristRotation * _palmInWrist;
                Vector3 shoulder = _shoulder.position;
                Vector3 pole = _rig.TransformDirection(_pole);
                if (!SeatedArmSolver.TrySolve(shoulder, wristTarget, _upperLength, _forearmLength, _side,
                        pole, _rig.TransformPoint(_previousElbow), _hasPreviousElbow, out var solved))
                {
                    SetVisible(false);
                    return;
                }

                Vector3 upper = (solved.ElbowPositionMeters - shoulder).normalized;
                Vector3 lower = (solved.SolvedWristPositionMeters - solved.ElbowPositionMeters).normalized;
                Vector3 normal = Vector3.Cross(upper, lower);
                if (normal.sqrMagnitude < 0.0001f)
                    normal = Vector3.ProjectOnPlane(_rig.TransformDirection(_bendNormal), lower);
                if (normal.sqrMagnitude < 0.0001f) normal = Vector3.Cross(pole, lower);
                _bendNormal = _rig.InverseTransformDirection(normal.normalized);
                _previousElbow = _rig.InverseTransformPoint(solved.ElbowPositionMeters);
                _hasPreviousElbow = true;

                _shoulder.rotation = Quaternion.LookRotation(upper, normal) * _upperOffset;
                Quaternion forearm = Quaternion.LookRotation(lower, normal) * _forearmOffset;
                Quaternion wristDelta = wristRotation * Quaternion.Inverse(forearm * _wristInElbow);
                float axial = Vector3.Dot(new Vector3(wristDelta.x, wristDelta.y, wristDelta.z), lower);
                if (axial * axial + wristDelta.w * wristDelta.w > 1e-8f)
                {
                    float twist = 2f * Mathf.Atan2(axial, wristDelta.w) * Mathf.Rad2Deg;
                    _roll = UpperLimbRomProfile.LabDefault.forearmPronation.Clamp(_roll + Mathf.DeltaAngle(_roll, twist));
                }
                _elbow.rotation = Quaternion.AngleAxis(_roll, lower) * forearm;
                _wrist.rotation = wristRotation;
                _twist.ApplyDisplayRoll(_side, _roll, _elbow.InverseTransformDirection(lower));
                _fingers.ApplyPreparedFingers(palmWorld * Vector3.up);
                SetVisible(true);
                if (!_reported)
                {
                    _reported = true;
                    Debug.Log($"[Game04 Dual Arms] {_side} full arm updated from tracked hand.");
                }
            }

            void SetVisible(bool visible)
            {
                if (_visible == visible) return;
                _visible = visible;
                _upperSkin.enabled = _forearmSkin.enabled = _palmSkin.enabled = visible;
            }

            internal void WriteContactFrame(System.IO.TextWriter writer, BareHandJointFrame input,
                                            Pose headPose, double time)
            {
                if (_contactJoints == null)
                {
                    var bones = _wrist.GetComponentInChildren<HandRigDriver>().GetComponentsInChildren<Transform>(true);
                    _contactJoints = new Transform[BareHandJointFrame.JointCount];
                    for (int i = 0; i < _contactJoints.Length; i++)
                        _contactJoints[i] = BareHandSkin.FindBone(bones, XRHandJointIDUtility.FromIndex(i));
                }
                int count = _contactJoints.Length;
                var sample = new ContactFrame
                {
                    frame = Time.frameCount, time = time, side = _side.ToString(), head = headPose,
                    valid = new bool[count], tracked = new Pose[count], model = new Pose[count],
                    modelVisible = _visible
                };
                Quaternion toTracking = Quaternion.Inverse(_space.rotation);
                for (int i = 0; i < count; i++)
                {
                    sample.valid[i] = input.TryGetJoint(XRHandJointIDUtility.FromIndex(i), out sample.tracked[i]);
                    Transform joint = _contactJoints[i];
                    sample.model[i] = new Pose(_space.InverseTransformPoint(joint.position),
                        toTracking * joint.rotation);
                }
                writer.WriteLine(JsonUtility.ToJson(sample));
            }
        }
    }
}
