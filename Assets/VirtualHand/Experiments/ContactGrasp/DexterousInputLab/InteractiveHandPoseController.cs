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
    public sealed class InteractiveHandPoseController : MonoBehaviour, ITrackedJointEpochSource
    {
        [Serializable]
        public sealed class HandControls
        {
            public Vector3 wristLocalPosition;
            public Vector3 wristLocalEuler;
            [Range(0f, 1f)] public float thumbCurl;
            [Range(0f, 1f)] public float indexCurl;
            [Range(0f, 1f)] public float middleCurl;
            [Range(0f, 1f)] public float ringCurl;
            [Range(0f, 1f)] public float littleCurl;
            [Range(0f, 1f)] public float indexSpread = 0.2f;
            [Range(0f, 1f)] public float ringSpread = 0.2f;
            [Range(0f, 1f)] public float littleSpread = 0.25f;

            public float Curl(int index)
            {
                switch (index)
                {
                    case 0: return thumbCurl;
                    case 1: return indexCurl;
                    case 2: return middleCurl;
                    case 3: return ringCurl;
                    case 4: return littleCurl;
                    default: return 0f;
                }
            }

            public void SetCurl(int index, float value)
            {
                value = Mathf.Clamp01(value);
                switch (index)
                {
                    case 0: thumbCurl = value; break;
                    case 1: indexCurl = value; break;
                    case 2: middleCurl = value; break;
                    case 3: ringCurl = value; break;
                    case 4: littleCurl = value; break;
                }
            }

            public float Spread(int index)
            {
                switch (index)
                {
                    case 1: return indexSpread;
                    case 3: return ringSpread;
                    case 4: return littleSpread;
                    default: return 0f;
                }
            }

            public void SetSpread(int index, float value)
            {
                value = Mathf.Clamp01(value);
                switch (index)
                {
                    case 1: indexSpread = value; break;
                    case 3: ringSpread = value; break;
                    case 4: littleSpread = value; break;
                }
            }
        }

        private static readonly string[] FingerLabels = { "Thumb", "Index", "Middle", "Ring", "Little" };
        private static readonly int[] MetacarpalIds = { 3, 7, 12, 17, 22 };
        private static readonly int[] ProximalIds = { 4, 8, 13, 18, 23 };
        private static readonly int[] IntermediateIds = { 0, 9, 14, 19, 24 };
        private static readonly int[] DistalIds = { 5, 10, 15, 20, 25 };
        private static readonly int[] TipIds = { 6, 11, 16, 21, 26 };
        private static readonly float[] SegmentLengths = { 0.018f, 0.023f, 0.022f };

        public XRHandsPoseProvider poseProvider;
        public Transform boardFrame;
        public HandControls left = new HandControls();
        public HandControls right = new HandControls();
        public bool showPoseControls = true;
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
            for (int finger = 0; finger < 5; finger++)
            {
                float spread = controls.Spread(finger);
                float spreadSign = finger == 1 ? mirror : -mirror;
                Vector3 direction = Quaternion.AngleAxis(
                    spread * spreadAngleDegrees * spreadSign, wristRotation * Vector3.up) * forward;
                float curl = Mathf.Clamp01(controls.Curl(finger));
                float bendDegrees = curl * 88f;
                Quaternion jointRotation = Quaternion.FromToRotation(Vector3.up, direction);
                Vector3 point = wristWorld + wristRotation * Vector3.forward * 0.052f +
                    lateral * offsets[finger] * mirror;
                if (finger == 0)
                    point += wristRotation * Vector3.right * -0.018f * mirror;
                Set(samples, MetacarpalIds[finger], new Pose(point, jointRotation));

                Vector3 bendAxis = Vector3.Cross(direction, wristRotation * Vector3.up).normalized;
                if (bendAxis.sqrMagnitude < 1e-8f)
                    bendAxis = wristRotation * Vector3.right;
                Vector3 bentDirection = Quaternion.AngleAxis(bendDegrees, bendAxis) * direction;
                Vector3 segment = bentDirection.normalized;
                Vector3 first = point + segment * SegmentLengths[0];
                Vector3 second = first + segment * SegmentLengths[1];
                Vector3 tip = second + segment * SegmentLengths[2];
                Set(samples, ProximalIds[finger], new Pose(point, jointRotation));
                if (IntermediateIds[finger] > 0)
                    Set(samples, IntermediateIds[finger], new Pose(first, jointRotation));
                Set(samples, DistalIds[finger], new Pose(second, jointRotation));
                Set(samples, TipIds[finger], new Pose(tip, jointRotation));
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
            if (!showPoseControls)
            {
                GUILayout.BeginArea(new Rect(10, 10, 150, 34), GUI.skin.box);
                if (GUILayout.Button("Show hand controls")) showPoseControls = true;
                GUILayout.EndArea();
                return;
            }
            DrawHandPanel("Left hand", left, new Rect(10, 48, 280, 448));
            DrawHandPanel("Right hand", right, new Rect(Screen.width - 290, 48, 280, 448));
        }

        private void DrawHandPanel(string title, HandControls controls, Rect rect)
        {
            GUILayout.BeginArea(rect, GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(title, GUI.skin.label);
            if (GUILayout.Button("Hide", GUILayout.Width(52))) showPoseControls = false;
            GUILayout.EndHorizontal();
            GUILayout.Label("Wrist position on board frame (m)");
            controls.wristLocalPosition.x = Slider("Across", controls.wristLocalPosition.x,
                -0.32f, 0.32f, 0.001f, "F3");
            controls.wristLocalPosition.y = Slider("Height", controls.wristLocalPosition.y,
                -0.02f, 0.28f, 0.001f, "F3");
            controls.wristLocalPosition.z = Slider("Along", controls.wristLocalPosition.z,
                -0.16f, 0.38f, 0.001f, "F3");
            controls.wristLocalEuler.x = Slider("Pitch", controls.wristLocalEuler.x,
                -90f, 90f, 0.25f, "F2");
            controls.wristLocalEuler.y = Slider("Yaw", controls.wristLocalEuler.y,
                -90f, 90f, 0.25f, "F2");
            controls.wristLocalEuler.z = Slider("Roll", controls.wristLocalEuler.z,
                -90f, 90f, 0.25f, "F2");
            GUILayout.Space(4);
            GUILayout.Label("Independent finger curl");
            for (int i = 0; i < 5; i++)
                controls.SetCurl(i, Slider(FingerLabels[i], controls.Curl(i),
                    0f, 1f, 0.01f, "F2"));
            GUILayout.Label("Finger spread");
            controls.SetSpread(1, Slider("Index", controls.Spread(1), 0f, 1f, 0.01f, "F2"));
            controls.SetSpread(3, Slider("Ring", controls.Spread(3), 0f, 1f, 0.01f, "F2"));
            controls.SetSpread(4, Slider("Little", controls.Spread(4), 0f, 1f, 0.01f, "F2"));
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
