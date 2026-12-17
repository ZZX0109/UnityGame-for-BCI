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

        bool wristsOnly;
        internal void ShowShortWrists()
        {
            if (wristsOnly) return;
            wristsOnly=true;
            _left?.Shorten();
            _right?.Shorten();
        }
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

        internal TrackedTasks.TrackedDesk Desk { get; set; }
        internal Pose TrackingHead => new Pose(trackingSpace.InverseTransformPoint(head.position),
            Quaternion.Inverse(trackingSpace.rotation)*head.rotation);
        internal float DisplayWidth(bool left) => (left?_left:_right)?.Width ?? 0;
        internal float MappingMs { get; private set; }
        internal int Calibration(bool left) => (left ? _left : _right)?.Samples ?? 0;

        internal void Apply(BareHandJointFrame left, BareHandJointFrame right, Pose? replayHead = null)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            if (_left == null) Bind();

            Vector3 facing = Vector3.ProjectOnPlane(
                replayHead?.forward ?? trackingSpace.InverseTransformDirection(head.forward), Vector3.up);
            if (facing.sqrMagnitude > 0.04f) _bodyYaw = Quaternion.LookRotation(facing, Vector3.up);
            Vector3 eye = replayHead?.position ?? trackingSpace.InverseTransformPoint(head.position);
            transform.SetLocalPositionAndRotation(eye - _bodyYaw * _eyeOffset, _bodyYaw);

            var a = _left.Prepare(left);
            var b = _right.Prepare(right);
            HandDisplayContacts.Solve(a, b);
            if (Desk!=null)
            {
                a?.Constrain(Desk,trackingSpace,left.UpdatedAt);
                b?.Constrain(Desk,trackingSpace,right.UpdatedAt);
            }
            if (a != null) _left.Apply(wristsOnly,Desk);
            if (b != null) _right.Apply(wristsOnly,Desk);
            MappingMs = (float)((Time.realtimeSinceStartupAsDouble - start) * 1000);
        }

        [Serializable]
        internal sealed class ContactFrame
        {
            public int frame;
            public double time;
            public string side;
            public Pose head;
            public bool[] valid;
            public Pose[] tracked;
            public Pose[] model,preDisplay,corrected;
            public bool modelVisible;
            public long dynamicSequence;
            public int receivedFrame, calibration;
            public int[] trackingState;
            public float[] radii;
            public float[] rawBoneM,modelBoneM;
            public float rawPalmWidthM,modelPalmWidthM;
            public Matrix4x4 trackingToWorld;
            public string units="m";
            public bool isRigidOrigin;
            public double receivedTime;
            public float mappingMs, beforeDepthMm, afterDepthMm, maxCorrectionMm;
        }

        // XR joint indices: wrist, palm and five distinct finger chains.
        // Never join a tip to the next metacarpal. Missing spans stay -1.
        internal static float[] BoneSpans(Pose[] joints,bool[] visible)
        {
            var lengths=new float[joints.Length];
            for(int i=0;i<joints.Length;i++)
            {
                int parent=i==0?-1:(i==1 || i==2 || i==6 || i==11 || i==16 || i==21)?0:i-1;
                lengths[i]=parent<0 || (visible!=null && (!visible[i] || !visible[parent]))?
                    -1f:Vector3.Distance(joints[i].position,joints[parent].position);
            }
            return lengths;
        }
        internal void HideOverlay() { _left?.HideOverlay(); _right?.HideOverlay(); }
        Material overlayMaterial;
        internal void DrawOverlay(BareHandJointFrame left, BareHandJointFrame right)
        {
            if (!overlayMaterial)
                overlayMaterial = new Material(Resources.Load<Shader>("HandTrackingOverlay"));
            _left.Draw(left, overlayMaterial);
            _right.Draw(right, overlayMaterial);
        }

        internal void WriteContactFrame(System.IO.TextWriter writer, BareHandJointFrame left,
                                        BareHandJointFrame right, double time, int? replayFrame = null,
                                        Pose? replayHead = null)
        {
            var headPose = new Pose(trackingSpace.InverseTransformPoint(head.position),
                Quaternion.Inverse(trackingSpace.rotation) * head.rotation);
            _left.WriteContactFrame(writer, left, replayHead ?? headPose, time, replayFrame ?? Time.frameCount, MappingMs);
            _right.WriteContactFrame(writer, right, replayHead ?? headPose, time, replayFrame ?? Time.frameCount, MappingMs);
        }

        internal SkinnedMeshRenderer VisiblePalm(bool left) => (left?_left:_right)?.VisiblePalm;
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
            if (wristsOnly)
            {
                _left.Shorten();
                _right.Shorten();
            }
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
            if (overlayMaterial) Destroy(overlayMaterial);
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
            internal SkinnedMeshRenderer VisiblePalm=>_visible?_palmSkin:null;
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
                    _forearmSkin);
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

            Pose palm;
            internal float Width => _fingers.Width;
            internal int Samples => _fingers.Samples;
            internal HandDisplayContacts Prepare(BareHandJointFrame frame)
            {
                if (!_fingers.TryPrepare(frame, out palm))
                {
                    SetVisible(false);
                    _hasPreviousElbow = false;
                    _roll = 0;
                    return null;
                }
                return _fingers.Contacts;
            }

            internal void Apply(bool shortWrist,TrackedTasks.TrackedDesk desk)
            {
                Quaternion palmWorld = _space.rotation * palm.rotation;
                Quaternion wristRotation = palmWorld * _wristInPalm;
                Vector3 wristTarget = _space.TransformPoint(palm.position + _fingers.Contacts.WristOffset)
                    - wristRotation * _palmInWrist;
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
                // In the wrist-only view the 71 mm forearm segment must clear the table
                // too. Change the untracked forearm slope, never the measured grip.
                if(shortWrist && desk!=null && desk.Mode<=2)
                {
                    var end=wristTarget-lower*.062f;
                    float rise=desk.TablePush(end,.032f);
                    if(rise>0)
                    {
                        float y=Mathf.Clamp(lower.y-rise/.062f,-.98f,.98f);
                        var flat=Vector3.ProjectOnPlane(lower,Vector3.up).normalized;
                        if(flat.sqrMagnitude>.5f) lower=flat*Mathf.Sqrt(1-y*y)+Vector3.up*y;
                    }
                }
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
                // In wrist-only mode an invisible upper arm must not pull the
                // corrected hand back through a wall at the IK reach limit.
                if(shortWrist) _elbow.position+=wristTarget-_wrist.position;
                _twist.ApplyDisplayRoll(_side, _roll, _elbow.InverseTransformDirection(lower));
                _fingers.ApplyPreparedFingers(palmWorld * Vector3.up);
                SetVisible(true);
                if (!_reported)
                {
                    _reported = true;
                    Debug.Log($"[Game04 Dual Arms] {_side} full arm updated from tracked hand.");
                }
            }

            // Only the runtime wrist-bend mesh is edited. Preserve the palm seam and original bone weights.
            internal void Shorten()
            {
                _upperSkin.forceRenderingOff = true;
                var mesh = _forearmSkin.sharedMesh;
                var vertices = mesh.vertices;
                var tags = mesh.uv3;
                var fromBone = mesh.bindposes[0].inverse;
                var wrist = fromBone.MultiplyPoint3x4(_elbow.InverseTransformPoint(_wrist.position));
                var axis = (fromBone.MultiplyPoint3x4(Vector3.zero) - wrist).normalized;
                float end = 0;
                for (int i=0; i<vertices.Length; i++)
                    end = Mathf.Max(end, Vector3.Dot(vertices[i]-wrist,axis));
                for (int i=0; i<vertices.Length; i++)
                {
                    var delta = vertices[i]-wrist;
                    float depth = Vector3.Dot(delta,axis);
                    if (depth<=.012f) continue;
                    float t = tags[i]==Vector2.right ? 1 : Mathf.InverseLerp(.04f,end,depth);
                    float round = Mathf.Clamp01((t-.65f)/.35f)*Mathf.PI*.5f;
                    float length = Mathf.Min(depth,.04f) + .022f*Mathf.Min(1,t/.65f) + .009f*Mathf.Sin(round);
                    // Avoid squeezing the thicker mid-forearm silhouette into the short wrist.
                    float radial=1f-.21f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.012f,.06f,depth));
                    vertices[i] = wrist + axis*length + (delta-axis*depth)*(radial*Mathf.Cos(round));
                }
                var normals = mesh.normals;
                mesh.vertices = vertices;
                mesh.RecalculateNormals();
                var rounded = mesh.normals;
                for (int i=0; i<vertices.Length; i++)
                    if (Vector3.Dot(vertices[i]-wrist,axis)<=.012f) rounded[i]=normals[i];
                mesh.normals = rounded;

                // A bridge triangle spanning separate hand UV islands samples
                // non-skin texels. Use its authored vertex tone at that seam.
                var uv=mesh.uv;
                var colors=mesh.colors;
                var triangles=mesh.triangles;
                for(int i=0;i<triangles.Length;i+=3)
                {
                    int a=triangles[i],b=triangles[i+1],c=triangles[i+2];
                    if((uv[a]-uv[b]).sqrMagnitude<.25f && (uv[b]-uv[c]).sqrMagnitude<.25f &&
                       (uv[c]-uv[a]).sqrMagnitude<.25f) continue;
                    for(int j=i;j<i+3;j++)
                    {
                        int v=triangles[j];
                        colors[v].a=Mathf.Min(colors[v].a,.919f);
                    }
                }
                mesh.colors=colors;
            }

            void SetVisible(bool visible)
            {
                if (_visible == visible) return;
                _visible = visible;
                _upperSkin.enabled = _forearmSkin.enabled = _palmSkin.enabled = visible;
            }

            HandTrackingOverlay overlay;
            internal void HideOverlay()=>overlay?.Hide();
            internal void Draw(BareHandJointFrame input, Material material)
            {
                if (overlay == null) overlay = new HandTrackingOverlay(_space, material);
                EnsureJoints();
                overlay.Draw(input, _contactJoints, _space, _visible);
            }

            void EnsureJoints()
            {
                if (_contactJoints == null)
                {
                    var bones = _wrist.GetComponentInChildren<HandRigDriver>().GetComponentsInChildren<Transform>(true);
                    _contactJoints = new Transform[BareHandJointFrame.JointCount];
                    for (int i = 0; i < _contactJoints.Length; i++)
                        _contactJoints[i] = BareHandSkin.FindBone(bones, XRHandJointIDUtility.FromIndex(i));
                }
            }

            internal void WriteContactFrame(System.IO.TextWriter writer, BareHandJointFrame input,
                                            Pose headPose, double time, int frameNumber, float mappingMs)
            {
                EnsureJoints();
                int count = _contactJoints.Length;
                var sample = new ContactFrame
                {
                    frame = frameNumber, time = time, side = _side.ToString(), head = headPose,
                    dynamicSequence=input.Sequence,
                    receivedFrame = input.ReceivedFrame, receivedTime = input.IsTracked ? input.UpdatedAt : -1,
                    calibration = Samples, trackingState = input.TrackingState, radii = input.Radius,
                    mappingMs = mappingMs,
                    beforeDepthMm = _visible ? _fingers.Contacts.Before * 1000 : 0,
                    afterDepthMm = _visible ? _fingers.Contacts.After * 1000 : 0,
                    maxCorrectionMm = _visible ? _fingers.Contacts.MaxCorrection * 1000 : 0,
                    valid = new bool[count], tracked = new Pose[count], model = new Pose[count],
                    preDisplay=_visible?_fingers.Contacts.BeforeDisplay:null,
                    corrected=_visible?_fingers.Contacts.AfterDisplay:null,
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
                int index=XRHandJointID.IndexProximal.ToIndex();
                int little=XRHandJointID.LittleProximal.ToIndex();
                sample.trackingToWorld=_space.localToWorldMatrix;
                sample.isRigidOrigin=(_space.lossyScale-Vector3.one).sqrMagnitude<1e-8f;
                sample.rawBoneM=BoneSpans(sample.tracked,sample.valid);
                sample.modelBoneM=_visible?BoneSpans(sample.model,null):null;
                sample.rawPalmWidthM=sample.valid[index] && sample.valid[little]?
                    Vector3.Distance(sample.tracked[index].position,sample.tracked[little].position):-1f;
                sample.modelPalmWidthM=_visible?
                    Vector3.Distance(sample.model[index].position,sample.model[little].position):-1f;
                writer.WriteLine(JsonUtility.ToJson(sample));
            }
        }
    }
}
