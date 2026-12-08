using System;
using System.Collections.Generic;
using System.Globalization;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// Copies Dynamic XR Hands updates into the existing package-independent
    /// 26-joint source seam. The pose values are XR Origin local; timestamps
    /// are Unity monotonic receipt times because XR Hands exposes no sensor
    /// timestamp in this callback.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/XR Hands Tracked Joint Source")]
    [DisallowMultipleComponent]
    public sealed class XRHandsTrackedJointSource : MonoBehaviour,
        ITrackedJointEpochSource,
        ITrackedJointSequenceSource,
        ITrackedJointPerSideTimestampSource
    {
        const double SubsystemSearchIntervalS = 0.5d;

        [Tooltip("The XR Origin whose local space matches the poses emitted by XRHandSubsystem.")]
        public Transform trackingOrigin;

        readonly List<XRHandSubsystem> _subsystems = new List<XRHandSubsystem>(2);
        readonly TrackedJointSample[] _leftSamples =
            new TrackedJointSample[TrackedJointSourceSeam.JointCount];
        readonly TrackedJointSample[] _rightSamples =
            new TrackedJointSample[TrackedJointSourceSeam.JointCount];

        XRHandSubsystem _subsystem;
        string _trackingOriginId = string.Empty;
        double _nextSubsystemSearchAt;
        double _leftTimestamp = -1d;
        double _rightTimestamp = -1d;
        long _leftSequence;
        long _rightSequence;
        long _leftEpoch;
        long _rightEpoch;
        bool _leftPending;
        bool _rightPending;

        /// <summary>True while the attached OpenXR hand subsystem is running.</summary>
        public bool IsRunning => isActiveAndEnabled && _subsystem != null && _subsystem.running;

        /// <summary>Monotonic Unity receipt time of the newest hand update.</summary>
        public double Timestamp => Math.Max(_leftTimestamp, _rightTimestamp);

        /// <summary>Origin label assigned from the XR Origin transform.</summary>
        public string TrackingOriginId => _trackingOriginId;

        /// <summary>This source emits measured XR device data when the subsystem is available.</summary>
        public string InputSource => "device";

        void OnEnable()
        {
            if (trackingOrigin)
                ConfigureTrackingOrigin(trackingOrigin);
            TryBindRunningSubsystem();
        }

        void Update()
        {
            if (IsRunning || Time.realtimeSinceStartupAsDouble < _nextSubsystemSearchAt)
                return;
            TryBindRunningSubsystem();
        }

        void OnDisable()
        {
            if (_subsystem != null)
                _subsystem.updatedHands -= OnUpdatedHands;
            _subsystem = null;
            _leftPending = false;
            _rightPending = false;
        }

        /// <summary>
        /// Set the coordinate-frame owner before attaching this source to the
        /// Host. XR Hands poses are already local to this origin and are not
        /// transformed a second time.
        /// </summary>
        public void ConfigureTrackingOrigin(Transform origin)
        {
            if (!origin)
                throw new ArgumentNullException(nameof(origin));

            string id = string.IsNullOrWhiteSpace(origin.name)
                ? "xr-origin-" + origin.GetInstanceID().ToString(CultureInfo.InvariantCulture)
                : origin.name;
            if (trackingOrigin == origin && string.Equals(_trackingOriginId, id, StringComparison.Ordinal))
                return;

            trackingOrigin = origin;
            _trackingOriginId = id;
            _leftPending = false;
            _rightPending = false;
            AdvanceEpochs();
        }

        /// <summary>
        /// Try to take the latest Dynamic update for one hand. Each hand has
        /// its own pending flag, timestamp, sequence and reusable 26-sample
        /// buffer, so an update from the opposite hand cannot relabel it.
        /// </summary>
        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            if (side == SeatedHandSide.Left && _leftPending)
            {
                _leftPending = false;
                samples = _leftSamples;
                return true;
            }

            if (side == SeatedHandSide.Right && _rightPending)
            {
                _rightPending = false;
                samples = _rightSamples;
                return true;
            }

            samples = null;
            return false;
        }

        /// <summary>Timestamp in Unity realtimeSinceStartupAsDouble seconds for one side.</summary>
        public double GetSourceTimestamp(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _leftTimestamp :
            side == SeatedHandSide.Right ? _rightTimestamp : -1d;

        public long GetSourceEpoch(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _leftEpoch :
            side == SeatedHandSide.Right ? _rightEpoch : -1L;

        public bool TryGetSourceSequence(SeatedHandSide side, out long sequence)
        {
            sequence = side == SeatedHandSide.Left ? _leftSequence :
                side == SeatedHandSide.Right ? _rightSequence : 0L;
            return (side == SeatedHandSide.Left || side == SeatedHandSide.Right) && sequence > 0L;
        }

        void TryBindRunningSubsystem()
        {
            _nextSubsystemSearchAt = Time.realtimeSinceStartupAsDouble + SubsystemSearchIntervalS;
            _subsystems.Clear();
            SubsystemManager.GetSubsystems(_subsystems);

            XRHandSubsystem runningSubsystem = null;
            for (int i = 0; i < _subsystems.Count; i++)
            {
                XRHandSubsystem candidate = _subsystems[i];
                if (candidate != null && candidate.running)
                {
                    runningSubsystem = candidate;
                    break;
                }
            }

            if (ReferenceEquals(runningSubsystem, _subsystem))
                return;

            if (_subsystem != null)
                _subsystem.updatedHands -= OnUpdatedHands;

            _subsystem = runningSubsystem;
            _leftPending = false;
            _rightPending = false;
            if (_subsystem != null)
            {
                AdvanceEpochs();
                _subsystem.updatedHands += OnUpdatedHands;
            }
        }

        void OnUpdatedHands(XRHandSubsystem subsystem,
                            XRHandSubsystem.UpdateSuccessFlags updateSuccessFlags,
                            XRHandSubsystem.UpdateType updateType)
        {
            if (subsystem != _subsystem || updateType != XRHandSubsystem.UpdateType.Dynamic)
                return;

            double observedAt = Time.realtimeSinceStartupAsDouble;
            if ((updateSuccessFlags & XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints) != 0)
                CaptureHand(SeatedHandSide.Left, subsystem.leftHand, observedAt);
            if ((updateSuccessFlags & XRHandSubsystem.UpdateSuccessFlags.RightHandJoints) != 0)
                CaptureHand(SeatedHandSide.Right, subsystem.rightHand, observedAt);
        }

        void CaptureHand(SeatedHandSide side, XRHand hand, double observedAt)
        {
            TrackedJointSample[] samples = side == SeatedHandSide.Left ? _leftSamples : _rightSamples;
            bool handTracked = hand.isTracked;
            for (int id = 1; id <= TrackedJointSourceSeam.JointCount; id++)
            {
                Pose pose = new Pose(Vector3.zero, Quaternion.identity);
                bool valid = false;
                if (handTracked)
                {
                    XRHandJoint joint = hand.GetJoint((XRHandJointID)id);
                    valid = joint.TryGetPose(out pose) && IsFinitePose(pose);
                }

                samples[id - 1] = new TrackedJointSample
                {
                    JointId = id,
                    Pose = pose,
                    IsValid = valid
                };
            }

            if (side == SeatedHandSide.Left)
            {
                _leftTimestamp = NextTimestamp(observedAt, _leftTimestamp);
                _leftSequence++;
                _leftPending = true;
            }
            else
            {
                _rightTimestamp = NextTimestamp(observedAt, _rightTimestamp);
                _rightSequence++;
                _rightPending = true;
            }
        }

        void AdvanceEpochs()
        {
            _leftEpoch++;
            _rightEpoch++;
        }

        static double NextTimestamp(double observedAt, double previous) =>
            observedAt > previous ? observedAt : previous + 1e-9d;

        static bool IsFinitePose(Pose pose)
        {
            Vector3 position = pose.position;
            Quaternion rotation = pose.rotation;
            float normSquared = Quaternion.Dot(rotation, rotation);
            return IsFinite(position.x) && IsFinite(position.y) && IsFinite(position.z) &&
                IsFinite(rotation.x) && IsFinite(rotation.y) && IsFinite(rotation.z) &&
                IsFinite(rotation.w) && IsFinite(normSquared) && normSquared > 1e-10f;
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
