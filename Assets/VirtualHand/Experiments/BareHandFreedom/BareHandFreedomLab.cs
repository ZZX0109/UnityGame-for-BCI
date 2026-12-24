using System;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    [DefaultExecutionOrder(-10)]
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
        public Transform leftHandSkin;
        public Transform rightHandSkin;
        public BareHandDualArmRig dualArms;
        public Text trackingStatus;
        public HandReadout leftReadout;
        public HandReadout rightReadout;

        static readonly Color LeftColor = new Color(0.30f, 0.92f, 0.81f);
        static readonly Color RightColor = new Color(1f, 0.69f, 0.43f);
        static readonly Color WaitingColor = new Color(0.66f, 0.73f, 0.82f);
        const double HoldGestureS = 0.08;

        HandView _left;
        HandView _right;
        HandMappingSession _session;
        Text _upperFrame, _lowerFrame;
        float _nextReadoutAt;
        readonly StringBuilder[] _angleColumns =
            { new StringBuilder(40), new StringBuilder(40), new StringBuilder(40), new StringBuilder(40) };

        sealed class HandView
        {
            public BareHandSkin Skin;
            public HandReadout Readout;
            public Color Color;
            public HandGestureType Candidate;
            public HandGestureType Gesture;
            public double CandidateSince;
            public bool ReadoutTracked;
        }

        void Start()
        {
            _left = new HandView
            {
                Skin = dualArms ? null : new BareHandSkin(leftHandSkin, true),
                Readout = leftReadout,
                Color = LeftColor
            };
            _right = new HandView
            {
                Skin = dualArms ? null : new BareHandSkin(rightHandSkin, false),
                Readout = rightReadout,
                Color = RightColor
            };
#if UNITY_ANDROID && !UNITY_EDITOR
            if (dualArms)
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
                {
                    bool Flag(string key) => intent.Call<bool>("getBooleanExtra", key, false);
                    if (Flag("checkScanout"))
                    {
                        // One Unity frame ID above and below the centre of each eye.
                        // Different IDs in screencap indicate a mixed presentation, not a joint jump.
                        _upperFrame = FrameLabel(.075f);
                        _lowerFrame = FrameLabel(-.075f);
                    }
                    _session = new HandMappingSession(dualArms, Application.persistentDataPath,
                        Flag("replayHandContact"), Flag("captureHandContact"), Flag("guidedHandTests"),
                        Flag("showSkeletons"));
                }
            }
#endif
        }

        Text FrameLabel(float y)
        {
            var canvas = new GameObject("Scanout probe",typeof(RectTransform),typeof(Canvas)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = Camera.main;
            var rect = (RectTransform)canvas.transform;
            rect.SetParent(canvas.worldCamera.transform,false);
            rect.localPosition = new Vector3(.13f,y,.28f);
            rect.localScale = Vector3.one * .00022f;
            var label = new GameObject("Unity frame",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
            label.rectTransform.SetParent(rect,false);
            label.rectTransform.sizeDelta = new Vector2(360,90);
            label.font = trackingStatus.font;
            label.fontSize = 60;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = Color.yellow;
            label.raycastTarget = false;
            return label;
        }

        void LateUpdate()
        {
            if (_upperFrame) _upperFrame.text = _lowerFrame.text = (Time.frameCount % 100000).ToString("D5");
            if (_left == null || _right == null) return;

            double now = Time.realtimeSinceStartupAsDouble;
            if (_session != null)
            {
                if (!_session.Step(source.Left, source.Right, now))
                {
                    trackingStatus.text = _session.Label;
                    return;
                }
            }
            else if (dualArms) dualArms.Apply(source.Left, source.Right);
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

        void OnDestroy() => _session?.Dispose();

        string StatusLabel()
        {
            if (_session?.Label != null) return _session.Label;
            if (!source.LoaderActive) return "等待 OpenXR 头显";
            if (!source.ExtensionEnabled) return "当前 OpenXR 运行时未提供裸手关节";
            if (!source.HandSubsystemRunning) return "等待手部追踪启动";
            if (dualArms && (source.Left.IsTracked || source.Right.IsTracked))
                return $"实时映射   手型校准  左 {dualArms.Calibration(true)}/12   右 {dualArms.Calibration(false)}/12     映射 {dualArms.MappingMs:F2} ms";
            if (source.Left.IsTracked || source.Right.IsTracked) return "正在接收裸手关节";
            return "把手移入头显摄像头视野";
        }

        void UpdateHand(HandView hand, BareHandJointFrame frame, double now)
        {
            hand.Skin?.Apply(frame);
            if (!frame.IsTracked)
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
        }

        void UpdateReadout(HandView hand, BareHandJointFrame frame)
        {
            hand.ReadoutTracked = frame.IsTracked;
            hand.Readout.state.text = frame.IsTracked
                ? $"{frame.ValidJointCount}/{BareHandJointFrame.JointCount}  有效姿态  ·  {GestureLabel(hand.Gesture)}"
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

    }
}
