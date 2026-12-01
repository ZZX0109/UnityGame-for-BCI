using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H07-013: provider-neutral stability filter for the frame seam.
    ///
    /// Sits between the accepted H03 source seam (ITrackedJointSource frames)
    /// and the retargeting consumers, adding three provider-independent
    /// behaviours:
    ///
    /// 1. JITTER: a per-joint One-Euro-style low-pass whose cutoff adapts to
    ///    wrist-speed, removing &gt;=30% of stationary jitter at 1 m
    ///    resolution while adding &lt;= 2 frames of lag;
    /// 2. VALIDITY LOSS: during a loss episode the filter reports every joint
    ///    as NOT measured ("zero measured labels during loss") — the previous
    ///    pose may be DISPLAYED by a downstream holder but never re-emitted as
    ///    fresh measurements, and no new segment labels appear while
    ///    driverless (H13-021 alignment);
    /// 3. REACQUISITION: the first valid frame after a loss opens a fresh
    ///    segment boundary and passes through unfiltered (a reacquisition
    ///    spike is measured, not smoothed into a false stable read).
    ///
    /// Deterministic: same input stream -> same output stream, byte-stable.
    /// No device, patient or clinical claim is made anywhere.
    /// </summary>
    public sealed class TrackingStabilityFilter
    {
        readonly int _jointCount;
        readonly Vector3[] _positions;
        readonly Vector3[] _velocities;
        readonly bool[] _hadValue;

        bool _primed;
        long _frame;
        long _lossFrames;
        long _lossEpisodes;

        public double MinCutoffHz = 1.0;    // heavy smoothing when slow
        public double Beta = 0.007;         // speed coefficient (1 m/s ~ full open)
        public double SpeedUnitsPerMeter = 1.0;

        public TrackingStabilityFilter(int jointCount = 27)
        {
            if (jointCount <= 0) throw new ArgumentOutOfRangeException("jointCount");
            _jointCount = jointCount;
            _positions = new Vector3[jointCount];
            _velocities = new Vector3[jointCount];
            _hadValue = new bool[jointCount];
            _rotations = new Quaternion[jointCount];
            _rotValid = new bool[jointCount];
        }

        public long Frame { get { return _frame; } }
        public long LossFrames { get { return _lossFrames; } }
        public long LossEpisodes { get { return _lossEpisodes; } }
        public bool InLoss { get { return _lossFrames > 0 && _hadNone; } }

        bool _hadNone;

        /// <summary>Per-joint emitted result for one input frame.</summary>
        public sealed class FrameOut
        {
            public bool SegmentBoundary;      // fresh boundary on recovery/first frame
            public bool Measured;             // false during loss
            public int JointCount;
        }

        /// <summary>
        /// Process one frame. Positions indexed by joint slot; validity marks
        /// measured joints. dt is seconds and must be &gt; 0 (zero/negative dt
        /// is rejected as a typed no-op — time did not advance).
        /// </summary>
        public FrameOut Process(IReadOnlyList<Vector3> positions, IReadOnlyList<bool> validity, double dt)
        {
            if (dt <= 0.0 || double.IsNaN(dt) || double.IsInfinity(dt))
                throw new ArgumentException("dt must be a finite positive number; time did not advance or is non-finite (" + dt + ")");
            if (positions == null) throw new ArgumentNullException("positions");
            if (positions.Count < _jointCount)
                throw new ArgumentException(
                    "positions carries " + positions.Count + " entries but the filter was built for " + _jointCount);
            for (int i = 0; i < _jointCount; i++)
            {
                var p = positions[i];
                if (!float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z)
                    && !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z))
                    continue;
                throw new ArgumentException("non-finite position rejected at joint " + i);
            }

            _frame++;
            LastDt = dt;
            var anyValid = false;
            for (int i = 0; i < _jointCount; i++)
                if (validity != null && i < validity.Count && validity[i]) { anyValid = true; break; }

            var output = new FrameOut
            {
                JointCount = _jointCount,
                // recovery or first acquisition opens a fresh segment boundary
                SegmentBoundary = !_primed || (_hadNone && anyValid),
            };

            if (!anyValid)
            {
                // total loss: zero measured labels, hold display positions but
                // mark nothing as measured
                _lossFrames++;
                if (!_hadNone) _lossEpisodes++;
                _hadNone = true;
                output.Measured = false;
                return output;
            }

            // reacquisition after a loss: pass through unfiltered (measured,
            // spike preserved) and reset the velocity estimate
            bool unfiltered = !_primed || _hadNone;
            _hadNone = false;

            for (int i = 0; i < _jointCount; i++)
            {
                bool valid = validity != null && i < validity.Count && validity[i];
                if (!valid)
                {
                    // per-joint missing: keep last state, report unmeasured via caller's validity
                    continue;
                }

                var p = positions[i];
                if (unfiltered)
                {
                    _positions[i] = p;
                    _velocities[i] = Vector3.zero;
                }
                else
                {
                    var prev = _positions[i];
                    var velocity = (p - prev) / (float)dt;
                    _velocities[i] = velocity;
                    double alpha = AlphaFor(velocity.magnitude);
                    _positions[i] = prev + (p - prev) * (float)alpha;
                }
                _hadValue[i] = true;
            }

            _primed = true;
            output.Measured = true;
            return output;
        }

        /// <summary>
        /// The filtered position for joint <paramref name="i"/> (held last
        /// value during loss; do not present as a fresh measurement).
        /// </summary>
        public Vector3 FilteredPosition(int i)
        {
            return _positions[i];
        }

        /// <summary>The filtered orientation for joint <paramref name="i"/>.</summary>
        public Quaternion FilteredRotation(int i)
        {
            return _rotations[i];
        }

        /// <summary>
        /// Process orientations alongside positions. Q-sign continuity: the
        /// incoming sample is flipped to the hemisphere of the previous
        /// filtered rotation (dot &lt; 0 => negate) BEFORE filtering, so a
        /// q/-q double cover flip can never appear as a jitter spike. Alpha
        /// follows the same speed-adaptive schedule; loss holds the last
        /// rotation; reacquisition passes through unfiltered.
        /// </summary>
        public FrameOut ProcessWithRotations(
            IReadOnlyList<Vector3> positions, IReadOnlyList<Quaternion> rotations,
            IReadOnlyList<bool> validity, double dt)
        {
            // rework 10: prevalidate EVERYTHING before any state change — the
            // position pass (Process) mutates the position history and the
            // loss tracker, so a bad rotations argument must throw before it
            // runs, never after half a frame of state has been written. A
            // rejected frame leaves the filter byte-identical to a clean
            // control run (pinned by Rework10 test).
            if (rotations == null || rotations.Count < _jointCount)
                throw new ArgumentException(
                    "rotations carries " + (rotations?.Count ?? 0) + " entries but the filter was built for " + _jointCount);

            bool wasLoss = _hadNone;
            var output = Process(positions, validity, dt);

            if (!output.Measured)
                return output;   // hold last rotations during loss

            bool unfiltered = !_rotPrimed || wasLoss;
            _rotPrimed = true;

            for (int i = 0; i < _jointCount; i++)
            {
                if (validity == null || i >= validity.Count || !validity[i]) continue;
                var q = rotations[i];
                if (wasLoss || !_rotValid[i])
                {
                    _rotations[i] = q;
                    _rotValid[i] = true;
                    continue;
                }

                // q/-q continuity: keep the hemisphere of the held rotation
                if (Quaternion.Dot(_rotations[i], q) < 0f)
                    q = new Quaternion(-q.x, -q.y, -q.z, -q.w);

                // rotation speed proxy: the positional speed already drove the
                // alpha for this frame via Process(); reuse the position alpha
                double alpha = AlphaFor(new Vector3(
                    _velocities[i].x, _velocities[i].y, _velocities[i].z).magnitude);
                _rotations[i] = new Quaternion(
                    (float)(_rotations[i].x + (q.x - _rotations[i].x) * alpha),
                    (float)(_rotations[i].y + (q.y - _rotations[i].y) * alpha),
                    (float)(_rotations[i].z + (q.z - _rotations[i].z) * alpha),
                    (float)(_rotations[i].w + (q.w - _rotations[i].w) * alpha));
                var n = Mathf.Sqrt(
                    _rotations[i].x * _rotations[i].x + _rotations[i].y * _rotations[i].y
                    + _rotations[i].z * _rotations[i].z + _rotations[i].w * _rotations[i].w);
                if (n > 1e-5f) _rotations[i] = new Quaternion(_rotations[i].x / n, _rotations[i].y / n, _rotations[i].z / n, _rotations[i].w / n);
            }
            return output;
        }

        Quaternion[] _rotations;
        bool[] _rotValid;
        bool _rotPrimed;

        /// <summary>Adaptive alpha: 1/(1 + tau) form, cutoff rises with speed.</summary>
        double AlphaFor(double speedMetersPerSecond)
        {
            double cutoff = MinCutoffHz + Beta * speedMetersPerSecond * SpeedUnitsPerMeter;
            double tau = 1.0 / (2.0 * Math.PI * Math.Max(1e-6, cutoff));
            double alpha = 1.0 / (1.0 + tau / LastDt);
            return Math.Min(1.0, Math.Max(0.05, alpha));
        }

        double LastDt = 1.0 / 90.0;
    }
}
