using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H07-022: bounded reorder/resample/dropout/reacquisition buffer
    /// over canonical frames. Provenance-safe: a frame the buffer
    /// interpolates or replays is explicitly labelled
    /// <c>FrameBufferDecision.Labels.Interpolated</c> /
    /// <c>Held</c> and can never be labelled measured — predicted frames
    /// never masquerade as measurements. The buffer is bounded (capacity
    /// frames, oldest evicted), refuses time reversal inside its window,
    /// and models segment resets for reacquisition.
    /// </summary>
    public sealed class CanonicalFrameBuffer
    {
        /// <summary>How Sample() produced its result — provenance-safe labels.</summary>
        public enum Labels
        {
            /// <summary>No frame available at all (empty window).</summary>
            None = 0,

            /// <summary>An exact frame at the requested timestamp exists.</summary>
            Exact = 1,

            /// <summary>Interpolated BETWEEN two buffered frames (labelled predicted, never measured).</summary>
            Interpolated = 2,

            /// <summary>Replayed the newest buffered frame (t &gt; newest; bounded latency, labelled held/predicted).</summary>
            Held = 3,
        }

        /// <summary>One sampled result with explicit provenance.</summary>
        public struct Sampled
        {
            public Labels Label;
            public bool Measured;
            /// <summary>The interpolated/held pose (pose of the exact frame when Exact).</summary>
            public Pose Pose;
            public double Timestamp;
            /// <summary>The sequence of the newest real frame used (0 when None).</summary>
            public ulong AnchorSequence;
            /// <summary>Interpolation factor 0..1 between the two anchor frames (0 for Exact/Held).</summary>
            public double Alpha;
        }

        struct Frame
        {
            public Pose Pose;
            public double Timestamp;
            public bool Measured;
            public string Provenance;
            public ulong Sequence;
        }

        readonly int _capacity;
        readonly List<Frame> _frames = new List<Frame>(); // ascending timestamp
        readonly Dictionary<string, Frame> _lastByProvenance = new Dictionary<string, Frame>();
        ulong _lastSequence;
        double _segmentStartTimestamp;
        int _segment;

        /// <summary>Creates a buffer holding at most <paramref name="capacity"/> frames (min 2 for interpolation).</summary>
        public CanonicalFrameBuffer(int capacity = 90)
        {
            if (capacity < 2)
                throw new ArgumentException("capacity must be >= 2 for interpolation", nameof(capacity));
            _capacity = capacity;
        }

        /// <summary>Frames currently buffered.</summary>
        public int Count => _frames.Count;

        /// <summary>Current segment index (increments on every Reset).</summary>
        public int Segment => _segment;

        /// <summary>
        /// Push one canonical frame. Timestamps must be non-decreasing within
        /// a segment (time reversal is refused with the buffer untouched);
        /// duplicate timestamps REPLACE the buffered frame at that timestamp
        /// (same time, later sequence = the source corrected itself).
        /// The oldest frame is evicted when the buffer is full.
        /// </summary>
        public bool Push(Pose pose, double timestamp, string provenance, ulong sequence, bool measured)
        {
            if (double.IsNaN(timestamp) || double.IsInfinity(timestamp))
            {
                Debug.Log("[CanonicalFrameBuffer] push refused: non-finite timestamp");
                return false;
            }
            if (sequence <= _lastSequence && _lastSequence > 0)
            {
                Debug.Log($"[CanonicalFrameBuffer] push refused: stale sequence {sequence} (watermark {_lastSequence})");
                return false;
            }
            if (_frames.Count > 0 && timestamp < _frames[_frames.Count - 1].Timestamp)
            {
                Debug.Log($"[CanonicalFrameBuffer] push refused: time reversal {timestamp} < {_frames[_frames.Count - 1].Timestamp} (segment reset to re-acquire)");
                return false;
            }
            _lastSequence = sequence;

            var frame = new Frame
            {
                Pose = pose,
                Timestamp = timestamp,
                Measured = measured,
                Provenance = provenance ?? string.Empty,
                Sequence = sequence,
            };

            // duplicate timestamp: the later sequence replaces (source correction)
            if (_frames.Count > 0 && Math.Abs(_frames[_frames.Count - 1].Timestamp - timestamp) < 1e-12)
            {
                _frames[_frames.Count - 1] = frame;
                if (!string.IsNullOrEmpty(frame.Provenance))
                    _lastByProvenance[frame.Provenance] = frame;
                return true;
            }

            _frames.Add(frame);
            if (!string.IsNullOrEmpty(frame.Provenance))
                _lastByProvenance[frame.Provenance] = frame;

            // bounded: evict the oldest
            while (_frames.Count > _capacity)
                _frames.RemoveAt(0);
            return true;
        }

        /// <summary>
        /// Sample at <paramref name="timestamp"/>: Exact when a buffered frame
        /// matches, Interpolated strictly BETWEEN two buffered frames
        /// (labelled not-measured), Held when beyond the newest (bounded
        /// latency replay, labelled not-measured), None when the window is
        /// empty or the request is before the oldest buffered frame.
        /// </summary>
        public Sampled Sample(double timestamp)
        {
            if (_frames.Count == 0)
                return new Sampled { Label = Labels.None };

            var first = _frames[0];
            var last = _frames[_frames.Count - 1];

            if (timestamp < first.Timestamp)
                return new Sampled { Label = Labels.None, Timestamp = timestamp };

            if (Math.Abs(timestamp - last.Timestamp) < 1e-12)
                return From(first, last, last, Labels.Exact, 0);

            if (timestamp > last.Timestamp)
            {
                // held: bounded-latency replay of the newest frame, never measured
                return new Sampled
                {
                    Label = Labels.Held,
                    Measured = false, // predicted frames are never labelled measured
                    Pose = last.Pose,
                    Timestamp = timestamp,
                    AnchorSequence = last.Sequence,
                    Alpha = 0,
                };
            }

            // exact match or interpolation between brackets
            for (int i = 0; i < _frames.Count; i++)
            {
                if (Math.Abs(_frames[i].Timestamp - timestamp) < 1e-12)
                    return From(_frames[i], _frames[i], _frames[i], Labels.Exact, 0);
                if (i > 0 && _frames[i].Timestamp > timestamp)
                {
                    var a = _frames[i - 1];
                    var b = _frames[i];
                    double alpha = (timestamp - a.Timestamp) / (b.Timestamp - a.Timestamp);
                    var pose = a.Pose;
                    pose.position = Vector3.Lerp(a.Pose.position, b.Pose.position, (float)alpha);
                    pose.rotation = Quaternion.Slerp(a.Pose.rotation, b.Pose.rotation, (float)alpha);
                    return new Sampled
                    {
                        Label = Labels.Interpolated,
                        Measured = false, // interpolated frames are never labelled measured
                        Pose = pose,
                        Timestamp = timestamp,
                        AnchorSequence = b.Sequence,
                        Alpha = alpha,
                    };
                }
            }
            return new Sampled { Label = Labels.None, Timestamp = timestamp };
        }

        static Sampled From(Frame a, Frame b, Frame chosen, Labels label, double alpha)
        {
            return new Sampled
            {
                Label = label,
                Measured = chosen.Measured, // an exact frame keeps its own measured flag
                Pose = chosen.Pose,
                Timestamp = chosen.Timestamp,
                AnchorSequence = chosen.Sequence,
                Alpha = alpha,
            };
        }

        /// <summary>
        /// Declare reacquisition: clears the window (a new source starts at
        /// its own timestamps) and advances the segment. Drop-out history is
        /// dropped by design — the next push starts a fresh window.
        /// </summary>
        public void Reset()
        {
            _frames.Clear();
            _segment++;
            _segmentStartTimestamp = 0;
        }

        /// <summary>The newest buffered frame's timestamp (documented bounded latency = now − newest).</summary>
        public double NewestTimestamp => _frames.Count > 0 ? _frames[_frames.Count - 1].Timestamp : double.NegativeInfinity;
    }
}
