using System;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 11): the scene's SERIALIZABLE joint-frame source.
    /// Implements <see cref="ITrackedJointSource"/> as a scene component so
    /// the KeyboardHostAuthorityLink can reference it in the Inspector
    /// (no nonserialized fileID-0 binding). At runtime a replay driver or
    /// the production adapter feeds frames through <see cref="Submit"/>;
    /// the source never self-authorizes — trust still flows exclusively
    /// through the Link's epoch gate.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Tracked Joint Frame Source")]
    [DisallowMultipleComponent]
    public sealed class TrackedJointFrameSource : MonoBehaviour, ITrackedJointSource
    {
        private TrackedJointSample[] _samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
        private bool _hasFrame;
        private ulong _sequence;

        public double Timestamp { get; private set; }
        public bool IsRunning { get; private set; }
        public string TrackingOriginId => "keyboard-lab";
        public string InputSource => "scene-replay"; // declared: never a device label

        /// <summary>Latest audited frame sequence (audit mirror).</summary>
        public ulong Sequence => _sequence;

        private void Awake()
        {
            IsRunning = true;
        }

        /// <summary>
        /// Submits one full 26-joint frame (copies). Opens the session on
        /// the first frame.
        /// </summary>
        public void Submit(TrackedJointSample[] samples)
        {
            if (samples == null || samples.Length != TrackedJointSourceSeam.JointCount)
                throw new ArgumentException("frame must carry exactly JointCount samples");
            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i].JointId != i + 1)
                    throw new ArgumentException("samples must be ordered by official joint id");
                _samples[i] = samples[i];
            }
            _hasFrame = true;
            IsRunning = true;
            _sequence++;
        }

        /// <summary>Ends the session (tracking loss).</summary>
        public void Stop() => IsRunning = false;

        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            if (!_hasFrame)
            {
                samples = null;
                return false;
            }
            samples = (TrackedJointSample[])_samples.Clone();
            return true;
        }
    }
}
