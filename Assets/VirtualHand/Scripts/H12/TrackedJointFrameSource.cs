using System;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 12): the scene's SERIALIZABLE joint-frame
    /// source with REAL producer semantics. A producer (replay driver,
    /// production adapter — anything but the tests themselves) feeds
    /// frames per side through <see cref="Submit"/>; the timestamp must
    /// advance monotonically or the frame is refused, so freshness is
    /// guaranteed by construction. Stop() ends the session: no side is
    /// served afterwards until the next Submit re-opens it. The source
    /// never self-authorizes — trust flows exclusively through the
    /// Link's epoch gate backed by the real Host ticket.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Tracked Joint Frame Source")]
    [DisallowMultipleComponent]
    public sealed class TrackedJointFrameSource : MonoBehaviour, ITrackedJointSource
    {
        private TrackedJointSample[] _leftSamples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
        private TrackedJointSample[] _rightSamples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
        private readonly bool[] _sideHasFrame = new bool[2];
        private ulong _sequence;
        private double _lastTimestamp = double.NegativeInfinity;

        public double Timestamp { get; private set; }

        /// <summary>r13: producer session identity — increments on every
        /// Stop(); a fresh session never shares ticket identity with a
        /// dead one. Zero while no session is open.</summary>
        public long SessionEpoch { get; private set; }
        public long ProducerEpoch => SessionEpoch;
        public ulong ProducerSequence => Sequence;
        public bool IsRunning { get; private set; }
        public string TrackingOriginId => "keyboard-lab";

        [Tooltip("Declared producer of the submitted frames (provenance; never a device label).")]
        public string producerId = "scene-replay";

        public string InputSource => producerId; // provenance is explicit

        /// <summary>Latest audited frame sequence (audit mirror).</summary>
        public ulong Sequence => _sequence;

        private void Awake()
        {
            IsRunning = false; // a session opens on the FIRST submitted frame
        }

        /// <summary>
        /// Submits one full 26-joint frame for ONE side. The timestamp
        /// must advance strictly monotonically across BOTH sides (one
        /// producer clock) — a stale or non-advancing frame is refused.
        /// </summary>
        public void Submit(TrackedJointSample[] samples, double timestamp, SeatedHandSide side)
        {
            if (samples == null || samples.Length != TrackedJointSourceSeam.JointCount)
                throw new ArgumentException("frame must carry exactly JointCount samples");
            if (double.IsNaN(timestamp) || double.IsInfinity(timestamp))
                throw new ArgumentException("timestamp must be finite");
            if (timestamp <= _lastTimestamp)
                throw new ArgumentException("timestamp must advance monotonically");
            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i].JointId != i + 1)
                    throw new ArgumentException("samples must be ordered by official joint id");
            }
            var target = side == SeatedHandSide.Left ? _leftSamples : _rightSamples;
            for (int i = 0; i < samples.Length; i++)
            {
                target[i] = samples[i];
            }
            _sideHasFrame[side == SeatedHandSide.Left ? 0 : 1] = true;
            if (SessionEpoch == 0) SessionEpoch = 1; // first open

            _lastTimestamp = timestamp;
            Timestamp = timestamp;
            _hasFrame = true;
            IsRunning = true;
            _sequence++;
        }

        /// <summary>Ends the session (tracking loss): NO side is served
        /// until the next Submit re-opens it.</summary>
        public void Stop()
        {
            SessionEpoch++; // a new session after a stop is a NEW producer identity
            _sideHasFrame[0] = false;
            _sideHasFrame[1] = false;
            IsRunning = false;
        }

        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            // Session closed (never opened, or Stop()ed): nothing is served.
            if (!IsRunning || !_sideHasFrame[side == SeatedHandSide.Left ? 0 : 1])
            {
                samples = null;
                return false;
            }
            var src = side == SeatedHandSide.Left ? _leftSamples : _rightSamples;
            samples = (TrackedJointSample[])src.Clone();
            return true;
        }

        private bool _hasFrame; // kept for backward compatibility of audits
    }
}
