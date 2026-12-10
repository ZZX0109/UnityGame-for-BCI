using System;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    public sealed class BareHandFreedomLab : MonoBehaviour
    {
        [Serializable]
        public sealed class HandReadout
        {
            public Text state;
            public Text pose;
            public Text[] angles;
        }

        public BareHandTrackingSource source;
        public Transform trackingSpace;
        public Mesh jointMesh;
        public Mesh boneMesh;
        public Material skeletonMaterial;
        public Text trackingStatus;
        public HandReadout leftReadout;
        public HandReadout rightReadout;

        static readonly Color LeftColor = new Color(0.30f, 0.92f, 0.81f);
        static readonly Color RightColor = new Color(1f, 0.69f, 0.43f);
        static readonly Color WaitingColor = new Color(0.66f, 0.73f, 0.82f);
        const double HoldGestureS = 0.08;

        HandView _left;
        HandView _right;
        float _nextReadoutAt;
        readonly StringBuilder[] _angleColumns =
            { new StringBuilder(40), new StringBuilder(40), new StringBuilder(40), new StringBuilder(40) };

        sealed class HandView
        {
            public Transform Root;
            public HandReadout Readout;
            public Color Color;
            public Transform[] Joints = new Transform[BareHandJointFrame.JointCount];
            public Transform[] Bones = new Transform[BareHandJointFrame.JointCount];
            public XRHandJointID[] BoneParents = new XRHandJointID[BareHandJointFrame.JointCount];
            public HandGestureType Candidate;
            public HandGestureType Gesture;
            public double CandidateSince;
            public bool ReadoutTracked;
        }

        void Start()
        {
            _left = CreateHand("Left hand joints", LeftColor, leftReadout);
            _right = CreateHand("Right hand joints", RightColor, rightReadout);
        }

        void LateUpdate()
        {
            if (_left == null || _right == null) return;

            double now = Time.realtimeSinceStartupAsDouble;
            UpdateHand(_left, source.Left, now);
            UpdateHand(_right, source.Right, now);
            if (Time.unscaledTime < _nextReadoutAt &&
                _left.ReadoutTracked == source.Left.IsTracked && _right.ReadoutTracked == source.Right.IsTracked)
                return;

            _nextReadoutAt = Time.unscaledTime + 0.075f;
            trackingStatus.text = StatusLabel();
            UpdateReadout(_left, source.Left);
            UpdateReadout(_right, source.Right);
        }

        string StatusLabel()
        {
            if (!source.LoaderActive) return "等待 OpenXR 头显";
            if (!source.ExtensionEnabled) return "当前 OpenXR 运行时未提供裸手关节";
            if (!source.HandSubsystemRunning) return "等待手部追踪启动";
            if (source.Left.IsTracked || source.Right.IsTracked) return "正在接收裸手关节";
            return "把手移入头显摄像头视野";
        }

        void UpdateHand(HandView hand, BareHandJointFrame frame, double now)
        {
            bool visible = frame.IsTracked;
            hand.Root.gameObject.SetActive(visible);
            if (!visible)
            {
                hand.Candidate = hand.Gesture = HandGestureType.None;
                hand.CandidateSince = now;
                return;
            }

            var observed = frame.Classify(hand.Gesture == HandGestureType.Pinch);
            if (observed != hand.Candidate)
            {
                hand.Candidate = observed;
                hand.CandidateSince = now;
            }
            if (now - hand.CandidateSince >= HoldGestureS)
                hand.Gesture = observed;

            for (int i = 0; i < hand.Joints.Length; i++)
            {
                var id = XRHandJointIDUtility.FromIndex(i);
                bool hasJoint = frame.TryGetJoint(id, out Pose pose);
                Transform marker = hand.Joints[i];
                marker.gameObject.SetActive(hasJoint);
                if (hasJoint) marker.SetLocalPositionAndRotation(pose.position, pose.rotation);

                Transform bone = hand.Bones[i];
                if (!bone) continue;
                if (!hasJoint || !frame.TryGetJoint(hand.BoneParents[i], out Pose parent))
                {
                    bone.gameObject.SetActive(false);
                    continue;
                }

                Vector3 direction = pose.position - parent.position;
                float length = direction.magnitude;
                bone.gameObject.SetActive(length > 0.0001f);
                if (length <= 0.0001f) continue;
                bone.SetLocalPositionAndRotation((pose.position + parent.position) * 0.5f,
                    Quaternion.FromToRotation(Vector3.up, direction));
                bone.localScale = new Vector3(0.0045f, length * 0.5f, 0.0045f);
            }
        }

        void UpdateReadout(HandView hand, BareHandJointFrame frame)
        {
            hand.ReadoutTracked = frame.IsTracked;
            hand.Readout.state.text = frame.IsTracked
                ? $"{frame.ValidJointCount}/{BareHandJointFrame.JointCount}  关节  ·  {GestureLabel(hand.Gesture)}"
                : "未追踪";
            hand.Readout.state.color = frame.IsTracked ? hand.Color : WaitingColor;
            foreach (var column in _angleColumns) column.Clear();

            if (frame.IsTracked && frame.TryGetJoint(XRHandJointID.Wrist, out Pose wrist))
            {
                Vector3 p = wrist.position;
                Vector3 e = wrist.rotation.eulerAngles;
                hand.Readout.pose.text = FormattableString.Invariant(
                    $"腕位置 {p.x:F2}  {p.y:F2}  {p.z:F2} m\n腕旋转 {Signed(e.x):F0}°  {Signed(e.y):F0}°  {Signed(e.z):F0}°   捏距 {FormatGap(frame.PinchDistanceM)}");
            }
            else
                hand.Readout.pose.text = "腕位置 —    腕旋转 —\n捏距 —";

            for (int i = 0; i < BareHandJointFrame.FingerStarts.Length; i++)
            {
                if (i > 0) foreach (var column in _angleColumns) column.AppendLine();
                if (!frame.IsTracked)
                {
                    foreach (var column in _angleColumns) column.Append('—');
                    continue;
                }

                BareHandJointFrame.FingerAngles angles = frame.GetFingerAngles(i);
                AppendAngle(_angleColumns[0], angles.Base);
                AppendAngle(_angleColumns[1], angles.Middle);
                AppendAngle(_angleColumns[2], angles.Distal);
                AppendAngle(_angleColumns[3], angles.Spread);
            }
            for (int i = 0; i < _angleColumns.Length; i++)
                hand.Readout.angles[i].text = _angleColumns[i].ToString();
        }

        static float Signed(float angle) => Mathf.DeltaAngle(0f, angle);

        static string FormatGap(float metres) => float.IsNaN(metres)
            ? "—" : (metres * 1000f).ToString("F0", CultureInfo.InvariantCulture) + " mm";

        static void AppendAngle(StringBuilder column, float angle)
        {
            if (float.IsNaN(angle)) column.Append('—');
            else column.Append(angle.ToString("F0", CultureInfo.InvariantCulture)).Append('°');
        }

        static string GestureLabel(HandGestureType gesture)
        {
            switch (gesture)
            {
                case HandGestureType.Open: return "张手";
                case HandGestureType.Fist: return "握拳";
                case HandGestureType.Point: return "指向";
                case HandGestureType.Pinch: return "捏合";
                default: return "自由动作";
            }
        }

        HandView CreateHand(string objectName, Color color, HandReadout readout)
        {
            var root = new GameObject(objectName).transform;
            root.SetParent(trackingSpace, false);
            var hand = new HandView { Root = root, Readout = readout, Color = color };
            hand.BoneParents[XRHandJointID.Palm.ToIndex()] = XRHandJointID.Wrist;
            for (int i = 0; i < BareHandJointFrame.FingerStarts.Length; i++)
            {
                XRHandJointID joint = BareHandJointFrame.FingerStarts[i];
                hand.BoneParents[joint.ToIndex()] = XRHandJointID.Wrist;
                int jointsInFinger = i == 0 ? 4 : 5;
                for (int j = 1; j < jointsInFinger; j++)
                    hand.BoneParents[(joint + j).ToIndex()] = joint + j - 1;
            }

            var properties = new MaterialPropertyBlock();
            for (int i = 0; i < hand.Joints.Length; i++)
            {
                var id = XRHandJointIDUtility.FromIndex(i);
                properties.SetColor("_Color", color);
                Transform joint = MakeMarker(id.ToString(), root, jointMesh, properties);
                joint.localScale = Vector3.one * (id == XRHandJointID.Wrist ? 0.014f : 0.008f);
                hand.Joints[i] = joint;
                if (hand.BoneParents[i] != XRHandJointID.Invalid)
                {
                    properties.SetColor("_Color", Color.Lerp(color, new Color(0.25f, 0.45f, 0.56f), 0.37f));
                    hand.Bones[i] = MakeMarker(id + " link", root, boneMesh, properties);
                }
            }
            root.gameObject.SetActive(false);
            return hand;
        }

        Transform MakeMarker(string objectName, Transform parent, Mesh mesh, MaterialPropertyBlock properties)
        {
            var marker = new GameObject(objectName);
            marker.transform.SetParent(parent, false);
            marker.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = marker.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = skeletonMaterial;
            renderer.SetPropertyBlock(properties);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return marker.transform;
        }
    }
}
