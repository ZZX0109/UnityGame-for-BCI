using System;
using System.Globalization;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    /// <summary>
    /// User-adjustable software hand pose source. It feeds explicit joint
    /// samples to the existing XRHandsPoseProvider and relies on the existing
    /// Router and HandRigDriver as the only rig writer. Samples are synthetic
    /// REPLAY provenance and are never reported as measured device motion.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Dexterous Input Pose Controls")]
    [DisallowMultipleComponent]
    public sealed class InteractiveHandPoseController : MonoBehaviour, ITrackedJointEpochSource, ITrackedHandControlPoseSource
    {
        [Serializable]
        public sealed class HandControls
        {
            public Vector3 wristLocalPosition;
            public Vector3 wristLocalEuler;
            [Range(0f, 1f)] public float[] jointCurls = new float[15];
            [Range(0f, 1f)] public float thumbOpposition = 0.5f;
            [Range(0f, 1f)] public float indexSpread = 0.5f;
            [Range(0f, 1f)] public float middleSpread = 0.5f;
            [Range(0f, 1f)] public float ringSpread = 0.5f;
            [Range(0f, 1f)] public float littleSpread = 0.5f;

            public float JointCurl(int finger, int joint)
            {
                EnsureJointCurlStorage();
                if (finger < 0 || finger >= 5 || joint < 0 || joint >= 3) return 0f;
                return Mathf.Clamp01(jointCurls[finger * 3 + joint]);
            }

            public void SetJointCurl(int finger, int joint, float value)
            {
                EnsureJointCurlStorage();
                if (finger < 0 || finger >= 5 || joint < 0 || joint >= 3) return;
                jointCurls[finger * 3 + joint] = Mathf.Clamp01(value);
            }

            public float Curl(int index)
            {
                if (index < 0 || index >= 5) return 0f;
                return (JointCurl(index, 0) + JointCurl(index, 1) + JointCurl(index, 2)) / 3f;
            }

            public void SetCurl(int index, float value)
            {
                value = Mathf.Clamp01(value);
                // Compatibility control for tests and pose presets: one whole-finger
                // closure distributes flexion across MCP/PIP/DIP instead of copying
                // one scalar into every joint. Calibration UI uses JointCurl directly.
                SetJointCurl(index, 0, value * 0.30f);
                SetJointCurl(index, 1, value * 0.50f);
                SetJointCurl(index, 2, value * 0.30f);
            }

            public float Spread(int index)
            {
                switch (index)
                {
                    case 0: return thumbOpposition;
                    case 1: return indexSpread;
                    case 2: return middleSpread;
                    case 3: return ringSpread;
                    case 4: return littleSpread;
                    default: return 0.5f;
                }
            }

            public void SetSpread(int index, float value)
            {
                value = Mathf.Clamp01(value);
                switch (index)
                {
                    case 0: thumbOpposition = value; break;
                    case 1: indexSpread = value; break;
                    case 2: middleSpread = value; break;
                    case 3: ringSpread = value; break;
                    case 4: littleSpread = value; break;
                }
            }

            void EnsureJointCurlStorage()
            {
                if (jointCurls != null && jointCurls.Length == 15) return;
                var replacement = new float[15];
                if (jointCurls != null)
                    Array.Copy(jointCurls, replacement, Math.Min(jointCurls.Length, replacement.Length));
                jointCurls = replacement;
            }
        }

        private static readonly string[] FingerLabels = { "Thumb", "Index", "Middle", "Ring", "Little" };
        private static readonly string[][] JointLabels =
        {
            new[] { "CMC", "MCP", "IP" },
            new[] { "MCP", "PIP", "DIP" },
            new[] { "MCP", "PIP", "DIP" },
            new[] { "MCP", "PIP", "DIP" },
            new[] { "MCP", "PIP", "DIP" },
        };
        private static readonly int[] MetacarpalIds = { 3, 7, 12, 17, 22 };
        private static readonly int[] ProximalIds = { 4, 8, 13, 18, 23 };
        private static readonly int[] IntermediateIds = { 0, 9, 14, 19, 24 };
        private static readonly int[] DistalIds = { 5, 10, 15, 20, 25 };
        private static readonly int[] TipIds = { 6, 11, 16, 21, 26 };
        private static readonly float[] SegmentLengths = { 0.018f, 0.023f, 0.022f };
        private Vector2 _leftControlScrollPosition;
        private Vector2 _rightControlScrollPosition;

        public XRHandsPoseProvider poseProvider;
        public Transform boardFrame;
        public HandControls left = new HandControls();
        public HandControls right = new HandControls();
        public bool showPoseControls;
        public float spreadAngleDegrees = 24f;

        private readonly int[] lastReadFrame = { -1, -1 };
        private long sourceEpoch = 1;
        private bool wasEnabled;

        public string ProviderName => "Dexterous Input Software Replay Controls";
        public string InputSource => "replay";
        public string TrackingOriginId => "Neuralife.DexterousInputLab.World." + GetInstanceID();
        public double Timestamp => Time.realtimeSinceStartupAsDouble;
        public bool IsRunning => isActiveAndEnabled;
        public long SourceEpoch(SeatedHandSide side) => sourceEpoch;
        public string ControlSourceLabel => "software_replay_slider_control";

        public bool TryGetControlPose(SeatedHandSide side, float[] destination)
        {
            if ((side != SeatedHandSide.Left && side != SeatedHandSide.Right) ||
                destination == null || destination.Length != 20)
                return false;
            HandControls controls = side == SeatedHandSide.Left ? left : right;
            if (controls == null) return false;

            for (int finger = 0; finger < 5; finger++)
            {
                int offset = finger * 4;
                for (int joint = 0; joint < 3; joint++)
                    destination[offset + joint] = controls.JointCurl(finger, joint);
                destination[offset + 3] = controls.Spread(finger);
            }
            return true;
        }

        private void Awake()
        {
            if (poseProvider == null) poseProvider = GetComponent<XRHandsPoseProvider>();
            if (left == null) left = new HandControls();
            if (right == null) right = new HandControls();
        }

        private void OnEnable()
        {
            wasEnabled = true;
            lastReadFrame[0] = lastReadFrame[1] = -1;
        }

        private void OnDisable()
        {
            if (wasEnabled) sourceEpoch++;
            wasEnabled = false;
            lastReadFrame[0] = lastReadFrame[1] = -1;
        }

        public long GetSourceEpoch(SeatedHandSide side)
        {
            return side == SeatedHandSide.Left || side == SeatedHandSide.Right
                ? sourceEpoch : -1;
        }

        /// <summary>Start a fresh provenance epoch after a user-requested reset.</summary>
        public void BeginNewEpoch()
        {
            sourceEpoch++;
            lastReadFrame[0] = lastReadFrame[1] = -1;
        }

        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            samples = null;
            int sideIndex = side == SeatedHandSide.Left ? 0 : side == SeatedHandSide.Right ? 1 : -1;
            if (sideIndex < 0 || !IsRunning || lastReadFrame[sideIndex] == Time.frameCount)
                return false;
            lastReadFrame[sideIndex] = Time.frameCount;
            HandControls controls = sideIndex == 0 ? left : right;
            samples = BuildSamples(side, controls);
            return true;
        }

        private TrackedJointSample[] BuildSamples(SeatedHandSide side, HandControls controls)
        {
            var samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i].JointId = i + 1;
                samples[i].IsValid = false;
                samples[i].Pose = new Pose(Vector3.zero, Quaternion.identity);
            }
            Quaternion boardRotation = boardFrame != null ? boardFrame.rotation : Quaternion.identity;
            Vector3 wristWorld = boardFrame != null
                ? boardFrame.TransformPoint(controls.wristLocalPosition)
                : controls.wristLocalPosition;
            Quaternion wristRotation = boardRotation * Quaternion.Euler(controls.wristLocalEuler);
            Set(samples, 1, new Pose(wristWorld, wristRotation));
            Set(samples, 2, new Pose(wristWorld + wristRotation * Vector3.forward * 0.035f,
                wristRotation));

            float mirror = side == SeatedHandSide.Left ? -1f : 1f;
            Vector3 forward = wristRotation * Vector3.forward;
            Vector3 lateral = wristRotation * Vector3.right;
            float[] offsets = { -0.038f, -0.022f, -0.007f, 0.009f, 0.025f };
            // Encode each spread slider using the same relative-angle contract
            // consumed by HandJointRetargeter: index from middle, middle from
            // the palm axis, ring from middle, and little from ring. Rotating
            // every digit independently from the wrist axis made the mirrored
            // index sign wrong and caused ring/little controls to collapse to
            // neutral when all four sliders moved together.
            Vector3 middleBase = wristWorld + forward * 0.052f +
                lateral * offsets[2] * mirror;
            Vector3 indexBase = wristWorld + forward * 0.052f +
                lateral * offsets[1] * mirror;
            Vector3 littleBase = wristWorld + forward * 0.052f +
                lateral * offsets[4] * mirror;
            Vector3 palmPoint = wristWorld + forward * 0.035f;
            Vector3 palmLongitudinal = (middleBase - palmPoint).normalized;
            Vector3 palmLateral = littleBase - indexBase;
            Vector3 palmNormal = Vector3.Cross(palmLongitudinal, palmLateral).normalized;
            if (palmNormal.sqrMagnitude < 1e-8f)
                palmNormal = wristRotation * Vector3.up;
            float indexAngle = (controls.Spread(1) - 0.5f) * 2f * spreadAngleDegrees;
            float middleAngle = (controls.Spread(2) - 0.5f) * 2f * spreadAngleDegrees;
            float ringAngle = (controls.Spread(3) - 0.5f) * 2f * spreadAngleDegrees;
            float littleAngle = (controls.Spread(4) - 0.5f) * 2f * spreadAngleDegrees;
            Vector3 middleDirection = Quaternion.AngleAxis(middleAngle, palmNormal) *
                palmLongitudinal;
            Vector3 indexDirection = Quaternion.AngleAxis(-indexAngle, palmNormal) *
                middleDirection;
            Vector3 ringDirection = Quaternion.AngleAxis(ringAngle, palmNormal) *
                middleDirection;
            Vector3 littleDirection = Quaternion.AngleAxis(littleAngle, palmNormal) *
                ringDirection;
            for (int finger = 0; finger < 5; finger++)
            {
                Vector3 direction = finger == 0
                    ? Quaternion.AngleAxis(
                        (controls.Spread(0) - 0.5f) * 2f * spreadAngleDegrees * -mirror,
                        wristRotation * Vector3.up) * forward
                    : finger == 1 ? indexDirection
                    : finger == 2 ? middleDirection
                    : finger == 3 ? ringDirection
                    : littleDirection;
                Quaternion baseRotation = Quaternion.FromToRotation(Vector3.up, direction);
                Vector3 point = wristWorld + wristRotation * Vector3.forward * 0.052f +
                    lateral * offsets[finger] * mirror;
                if (finger == 0)
                    point += wristRotation * Vector3.right * -0.018f * mirror;
                Vector3 bendAxis = Vector3.Cross(direction, wristRotation * Vector3.up).normalized;
                if (bendAxis.sqrMagnitude < 1e-8f)
                    bendAxis = wristRotation * Vector3.right;
                Quaternion firstBend = Quaternion.AngleAxis(
                    controls.JointCurl(finger, 0) * 88f, bendAxis);
                Quaternion secondBend = Quaternion.AngleAxis(
                    controls.JointCurl(finger, 1) * 88f, bendAxis);
                Quaternion thirdBend = Quaternion.AngleAxis(
                    controls.JointCurl(finger, 2) * 88f, bendAxis);
                Vector3 firstDirection = firstBend * direction;
                Vector3 secondDirection = secondBend * firstDirection;
                Vector3 thirdDirection = thirdBend * secondDirection;
                Quaternion firstRotation = firstBend * baseRotation;
                Quaternion secondRotation = secondBend * firstRotation;
                Quaternion thirdRotation = thirdBend * secondRotation;
                Vector3 first = point + firstDirection * SegmentLengths[0];
                Vector3 second = first + secondDirection * SegmentLengths[1];
                Vector3 tip = second + thirdDirection * SegmentLengths[2];

                // Leave a real incoming segment at each non-thumb MCP for the per-joint retargeter.
                Vector3 metacarpal = finger == 0 ? point : point - direction * 0.015f;
                Set(samples, MetacarpalIds[finger], new Pose(metacarpal, baseRotation));
                if (finger == 0)
                {
                    Set(samples, ProximalIds[finger], new Pose(first, firstRotation));
                    Set(samples, DistalIds[finger], new Pose(second, secondRotation));
                }
                else
                {
                    Set(samples, ProximalIds[finger], new Pose(point, baseRotation));
                    Set(samples, IntermediateIds[finger], new Pose(first, firstRotation));
                    Set(samples, DistalIds[finger], new Pose(second, secondRotation));
                }
                Set(samples, TipIds[finger], new Pose(tip, thirdRotation));
            }
            return samples;
        }

        private static void Set(TrackedJointSample[] samples, int officialId, Pose pose)
        {
            if (officialId < 1 || officialId > TrackedJointSourceSeam.JointCount) return;
            samples[officialId - 1] = new TrackedJointSample
            {
                JointId = officialId,
                Pose = pose,
                IsValid = IsFinite(pose.position) && IsFinite(pose.rotation),
            };
        }

        private static bool IsFinite(Vector3 v) =>
            IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
        private static bool IsFinite(Quaternion q) =>
            IsFinite(q.x) && IsFinite(q.y) && IsFinite(q.z) && IsFinite(q.w) &&
            Quaternion.Dot(q, q) > 1e-10f;
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private void OnGUI()
        {
            if (!showPoseControls) return;
            float panelHeight = Mathf.Min(448f, Screen.height - 20f);
            DrawHandPanel("Left hand", left, new Rect(10, 10, 280, panelHeight));
            DrawHandPanel("Right hand", right,
                new Rect(Screen.width - 290, 10, 280, panelHeight));
        }

        private void DrawHandPanel(string title, HandControls controls, Rect rect)
        {
            GUILayout.BeginArea(rect, GUI.skin.box);
            GUILayout.Label(title, GUI.skin.label);
            GUILayout.Label("Software pose replay · not device tracking");
            GUILayout.Label("Wrist position on board frame (m)");
            controls.wristLocalPosition.x = Slider("Across", controls.wristLocalPosition.x,
                -0.32f, 0.38f, 0.001f, "F3");
            controls.wristLocalPosition.y = Slider("Height", controls.wristLocalPosition.y,
                -0.02f, 0.28f, 0.001f, "F3");
            controls.wristLocalPosition.z = Slider("Along", controls.wristLocalPosition.z,
                -0.21f, 0.38f, 0.001f, "F3");
            controls.wristLocalEuler.x = Slider("Pitch", controls.wristLocalEuler.x,
                -90f, 90f, 0.25f, "F2");
            controls.wristLocalEuler.y = Slider("Yaw", controls.wristLocalEuler.y,
                -90f, 90f, 0.25f, "F2");
            controls.wristLocalEuler.z = Slider("Roll", controls.wristLocalEuler.z,
                -90f, 90f, 0.25f, "F2");
            GUILayout.Space(4);
            GUILayout.Label("Per-joint curl · software replay");
            Vector2 scroll = ReferenceEquals(controls, left)
                ? _leftControlScrollPosition : _rightControlScrollPosition;
            scroll = GUILayout.BeginScrollView(scroll,
                GUILayout.Height(Mathf.Max(110f, rect.height - 190f)));
            for (int finger = 0; finger < 5; finger++)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(FingerLabels[finger]);
                for (int joint = 0; joint < 3; joint++)
                    controls.SetJointCurl(finger, joint, Slider(JointLabels[finger][joint],
                        controls.JointCurl(finger, joint), 0f, 1f, 0.01f, "F2"));
                controls.SetSpread(finger, Slider(finger == 0 ? "Oppose" : "Spread",
                    controls.Spread(finger), 0f, 1f, 0.01f, "F2"));
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();
            if (ReferenceEquals(controls, left)) _leftControlScrollPosition = scroll;
            else _rightControlScrollPosition = scroll;
            GUILayout.EndArea();
        }

        private static float Slider(string label, float value, float min, float max,
            float fineStep, string numberFormat)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(54));
            if (GUILayout.Button("-", GUILayout.Width(20))) value -= fineStep;
            value = GUILayout.HorizontalSlider(value, min, max);
            if (GUILayout.Button("+", GUILayout.Width(20))) value += fineStep;
            GUILayout.Label(value.ToString(numberFormat, CultureInfo.InvariantCulture),
                GUILayout.Width(42));
            GUILayout.EndHorizontal();
            return Mathf.Clamp(value, min, max);
        }
    }
}
