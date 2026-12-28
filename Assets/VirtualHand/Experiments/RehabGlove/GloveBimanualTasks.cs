// Rehab glove module r10: two more training-task engines (module 4,
// items 4 and 5) on the r8 task base — pure state machines, no scene,
// EditMode-drivable.
//
// GlovePinchTask — isolated thumb/index flexion, never a physical contact measurement.
// GloveBimanualTask— 双手协作: both hands' mean bends must enter the
//                    target window AND stay within the symmetry
//                    tolerance of each other (mirror-training core).
//                    One unit per synchronized hold; N reps.
//
// Lane-neutral like r8: tasks score motion, not provenance. Descriptive
// software scoring only; no patient data, no clinical claim.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    /// <summary>捏取: a precision pinch between the thumb and the
    /// index finger, held for the configured duration, repeated.</summary>
    public sealed class GlovePinchTask : GloveTaskBase
    {
        readonly float _minBend;
        bool waitForOpen;

        public GlovePinchTask(SeatedHandSide hand, int reps = 3,
            float minBend = 0.5f, double holdSeconds = 1.0)
            : base(hand, holdSeconds, reps)
        {
            if (reps <= 0) throw new ArgumentException("reps must be > 0");
            _minBend = Mathf.Clamp01(minBend);
        }

        public int RepsCompleted => UnitsCompleted;

        protected override bool InTargetZone(GloveFrame frame)
        {
            var thumb = Mathf.Clamp01(frame.Bend[GloveFingers.Thumb]);
            var index = Mathf.Clamp01(frame.Bend[GloveFingers.Index]);
            if (thumb <= .25f && index <= .25f) waitForOpen = false;
            return !waitForOpen && !frame.Mirror && thumb >= _minBend && index >= _minBend &&
                frame.Bend[2] < .3f && frame.Bend[3] < .3f && frame.Bend[4] < .3f;
        }

        protected override void OnUnitCompleted()
        {
            waitForOpen = true;
        }
    }

    /// <summary>双手协作: both hands move together — each hand's mean
    /// bend in the target window and the two means within the symmetry
    /// tolerance. The frame source must alternate hands? No: two
    /// analyzers would be cleaner, but r8's base is single-handed, so
    /// this task takes BOTH hands' frames per tick through Observe —
    /// call Update with the left frame and SetRight before/after; the
    /// zone check uses the last pair seen.</summary>
    public sealed class GloveBimanualTask
    {
        readonly SeatedHandSide _primaryHand;
        readonly float _targetBend;
        readonly float _symmetryTolerance;
        readonly double _holdSeconds;
        readonly int _reps;
        readonly float[] _rightBend = new float[GloveFingers.Count];
        readonly float[] _leftBend = new float[GloveFingers.Count];
        double _heldSeconds;
        double _lastLeftTimeS = double.NaN, _lastRightTimeS = double.NaN;
        GloveTaskState _state;
        int _repsCompleted;
        bool _hasLeft, _hasRight;

        public GloveBimanualTask(SeatedHandSide primaryHand,
            int reps = 3, float targetBend = 0.6f,
            float symmetryTolerance = 0.15f, double holdSeconds = 1.0)
        {
            if (reps <= 0) throw new ArgumentException("reps must be > 0");
            if (symmetryTolerance < 0f)
                throw new ArgumentException("tolerance must be >= 0");
            _primaryHand = primaryHand;
            _reps = reps;
            _targetBend = Mathf.Clamp01(targetBend);
            _symmetryTolerance = symmetryTolerance;
            _holdSeconds = holdSeconds;
        }

        public SeatedHandSide PrimaryHand => _primaryHand;
        public GloveTaskState State => _state;
        public int RepsCompleted => _repsCompleted;

        /// <summary>0..1 overall completion.</summary>
        public float Progress
        {
            get
            {
                if (_state == GloveTaskState.Completed) return 1f;
                var unitShare = 1f / _reps;
                var partial = Mathf.Clamp01(
                    (float)(_heldSeconds / _holdSeconds)) * unitShare;
                return Mathf.Clamp01(_repsCompleted * unitShare + partial);
            }
        }

        /// <summary>Feeds one hand's frame. The task advances its hold
        /// only when both hands reported a frame for the same tick
        /// window and the symmetric-zone check passes.</summary>
        public void Observe(GloveFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (_state == GloveTaskState.Completed) return;

            bool left = frame.Hand == SeatedHandSide.Left;
            if (frame.Mirror || !frame.Sane() || frame.TimeS <= (left ? _lastLeftTimeS : _lastRightTimeS)) { _heldSeconds = 0; paired = double.NaN; _hasLeft = _hasRight = false; return; }
            if (left) { Store(_leftBend, frame); _lastLeftTimeS = frame.TimeS; _hasLeft = true; }
            else { Store(_rightBend, frame); _lastRightTimeS = frame.TimeS; _hasRight = true; }
            if (!_hasLeft || !_hasRight) return;
            if (Math.Abs(_lastLeftTimeS - _lastRightTimeS) > .05) { paired = double.NaN; _heldSeconds = 0; return; }
            double now = Math.Max(_lastLeftTimeS, _lastRightTimeS);
            if (now - paired > .5) _heldSeconds = 0;
            else if (!double.IsNaN(paired) && now > paired) Advance(now, paired);
            paired = now;
            _hasLeft = _hasRight = false;
        }
        double paired = double.NaN;
        bool needsRelease;

        static void Store(float[] slot, GloveFrame frame)
        {
            for (var f = 0; f < GloveFingers.Count; f++)
                slot[f] = Mathf.Clamp01(frame.Bend[f]);
        }

        void Advance(double newerTimeS, double olderTimeS)
        {
            if (!_hasLeft || !_hasRight) return;
            var dt = newerTimeS - olderTimeS;
            if (dt <= 0) return;
            var leftMean = Mean(_leftBend);
            var rightMean = Mean(_rightBend);
            if (needsRelease)
            {
                if (leftMean <= .35f && rightMean <= .35f) needsRelease = false;
                return;
            }
            var inZone =
                leftMean >= _targetBend - _symmetryTolerance &&
                rightMean >= _targetBend - _symmetryTolerance &&
                Math.Abs(leftMean - rightMean) <= _symmetryTolerance;
            if (inZone)
            {
                _heldSeconds += dt;
                _state = GloveTaskState.Holding;
                if (_heldSeconds >= _holdSeconds)
                {
                    _repsCompleted++; needsRelease = true;
                    _heldSeconds = 0;
                    _state = GloveTaskState.Waiting;
                    if (_repsCompleted >= _reps)
                        _state = GloveTaskState.Completed;
                }
            }
            else
            {
                _heldSeconds = 0;
                _state = GloveTaskState.Waiting;
            }
        }

        static float Mean(float[] bends)
        {
            var sum = 0f;
            for (var f = 0; f < GloveFingers.Count; f++)
                sum += bends[f];
            return sum / GloveFingers.Count;
        }
    }
}
