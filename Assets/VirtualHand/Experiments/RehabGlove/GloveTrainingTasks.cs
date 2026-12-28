// Rehab glove module r8: training tasks (module 4, first two items)
// as pure state machines — no scene, no MonoBehaviour, drivable from
// the simulated source in EditMode tests and from the same runtime
// stack in a scene later.
//
// GloveGraspTask       — 握球/松球: the hand's mean bend must rise to
//                        the grasp bend, hold, drop to the release
//                        bend, hold. Each grasp+release cycle is a rep.
// GloveSingleFingerTask— 单指训练: fingers in order; the target finger
//                        must reach its bend window while the others
//                        stay below the isolation ceiling, hold, done.
//
// Both report progress 0..1 and are lane-neutral: they score motion,
// not provenance (the frames that feed them keep their own lanes;
// whatever a session recorder adds is labelled there). Descriptive
// software scoring only; no patient data, no clinical claim.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public enum GloveTaskState
    {
        Waiting,   // before the current hold started
        Holding,   // inside the target zone, accumulating hold time
        Completed, // all units done
    }

    /// <summary>Base plumbing: hand check, hold accumulation with
    /// reset-on-exit, progress normalisation. Subclasses decide what
    /// "inside the target zone" means and what a completed unit is.</summary>
    public abstract class GloveTaskBase
    {
        protected GloveTaskBase(SeatedHandSide hand, double holdSeconds,
            int plannedUnits)
        {
            if (holdSeconds <= 0)
                throw new ArgumentException("holdSeconds must be positive");
            if (plannedUnits <= 0)
                throw new ArgumentException("plannedUnits must be positive");
            Hand = hand;
            HoldSeconds = holdSeconds;
            PlannedUnits = plannedUnits;
        }

        public SeatedHandSide Hand { get; }
        public double HoldSeconds { get; }
        public GloveTaskState State { get; protected set; }
        protected int PlannedUnits { get; }
        protected double HeldSeconds { get; private set; }

        /// <summary>0..1 overall completion of the task.</summary>
        public float Progress
        {
            get
            {
                if (State == GloveTaskState.Completed) return 1f;
                var unitShare = 1f / PlannedUnits;
                var partial = Mathf.Clamp01(
                    (float)(HeldSeconds / HoldSeconds)) * unitShare;
                return Mathf.Clamp01(UnitsCompleted * unitShare + partial);
            }
        }

        /// <summary>How many target-zone holds have completed.</summary>
        public int UnitsCompleted { get; private set; }

        double lapse;
        double _lastTimeS = double.NaN;

        /// <summary>Feeds one frame; returns the state after the
        /// update. Frames must be sequential in time.</summary>
        public GloveTaskState Update(GloveFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (frame.Hand != Hand)
                throw new ArgumentException(
                    $"task is for {Hand}, got {frame.Hand}");
            if (!double.IsNaN(_lastTimeS) && frame.TimeS < _lastTimeS)
                throw new ArgumentException(
                    "frames must be sequential in time");
            var dt = double.IsNaN(_lastTimeS)
                ? 0.0 : frame.TimeS - _lastTimeS;
            _lastTimeS = frame.TimeS;

            if (State == GloveTaskState.Completed) return State;

            if (InTargetZone(frame))
            {
                HeldSeconds += dt; lapse = 0;
                State = HeldSeconds > 0
                    ? GloveTaskState.Holding : State;
                if (HeldSeconds >= HoldSeconds)
                {
                    UnitsCompleted++;
                    HeldSeconds = 0;
                    State = GloveTaskState.Waiting; // next unit's hold
                    OnUnitCompleted();
                    if (UnitsCompleted >= PlannedUnits)
                        State = GloveTaskState.Completed;
                }
            }
            else if (LapseSeconds > 0f && HeldSeconds > 0)
            {
                // zone exit grace (r14): pause the hold, don't discard
                // it — a brief grip readjustment is not "put down"
                lapse += dt;
                if(lapse > LapseSeconds + 1e-6) HeldSeconds = 0;
                if (HeldSeconds <= 0)
                {
                    // decayed past the grace: the cup was put down
                    HeldSeconds = 0;
                    State = GloveTaskState.Waiting;
                }
                else
                {
                    State = GloveTaskState.Holding;
                }
            }
            else
            {
                // lost the hold: the current unit starts over
                HeldSeconds = 0;
                State = GloveTaskState.Waiting;
            }
            return State;
        }

        /// <summary>Zone-exit grace in seconds before the current hold
        /// starts decaying (r14). 0 = instant reset (r8 semantics); a
        /// cup-hold uses a short grace so grip readjustments don't
        /// discard the hold. During the grace the hold stops
        /// accumulating and decays instead of being lost outright.</summary>
        protected virtual float LapseSeconds => 0f;

        /// <summary>Subclass: does this frame satisfy the target zone?</summary>
        protected abstract bool InTargetZone(GloveFrame frame);

        /// <summary>Subclass: bookkeeping when one unit completes.</summary>
        protected abstract void OnUnitCompleted();

        /// <summary>Mean bend across the five fingers.</summary>
        protected static float MeanBend(GloveFrame frame)
        {
            var sum = 0f;
            for (var f = 0; f < GloveFingers.Count; f++)
                sum += Mathf.Clamp01(frame.Bend[f]);
            return sum / GloveFingers.Count;
        }
    }

    /// <summary>握球/松球: reps of (grasp the ball, release it). The
    /// mean bend must rise to the grasp bend and hold, then fall to
    /// the release bend and hold. One unit per hold, two per rep.</summary>
    public sealed class GloveGraspTask : GloveTaskBase
    {
        readonly float _graspBend;
        readonly float _releaseBend;
        bool _grasped; // inside the current rep: awaiting release?

        public GloveGraspTask(SeatedHandSide hand, int reps = 3,
            float graspBend = 0.6f, float releaseBend = 0.2f,
            double holdSeconds = 1.0)
            : base(hand, holdSeconds, reps * 2)
        {
            if (reps <= 0) throw new ArgumentException("reps must be > 0");
            if (graspBend <= releaseBend)
                throw new ArgumentException(
                    "graspBend must be above releaseBend");
            _graspBend = graspBend;
            _releaseBend = releaseBend;
        }

        public int RepsCompleted =>
            UnitsCompleted / 2;

        protected override bool InTargetZone(GloveFrame frame)
        {
            var mean = MeanBend(frame);
            return _grasped ? mean <= _releaseBend : mean >= _graspBend;
        }

        protected override void OnUnitCompleted()
        {
            _grasped = !_grasped;
        }
    }

    /// <summary>单指训练: each finger in order must reach its bend
    /// window while the other four stay below the isolation ceiling
    /// (a fist "helping" the target finger does not count).</summary>
    public sealed class GloveSingleFingerTask : GloveTaskBase
    {
        readonly float _minBend;
        readonly float _isolationCeiling;
        int _nextFinger;

        public GloveSingleFingerTask(SeatedHandSide hand,
            float minBend = 0.5f, float isolationCeiling = 0.2f,
            double holdSeconds = 1.0)
            : base(hand, holdSeconds, GloveFingers.Count)
        {
            if (minBend <= isolationCeiling)
                throw new ArgumentException(
                    "minBend must be above isolationCeiling");
            _minBend = minBend;
            _isolationCeiling = isolationCeiling;
        }

        /// <summary>The finger currently being trained.</summary>
        public int CurrentFinger => Math.Min(_nextFinger,
            GloveFingers.Count - 1);

        protected override bool InTargetZone(GloveFrame frame)
        {
            for (var f = 0; f < GloveFingers.Count; f++)
            {
                var bend = Mathf.Clamp01(frame.Bend[f]);
                if (f == _nextFinger)
                {
                    if (bend < _minBend) return false;
                }
                else if (bend > _isolationCeiling) return false;
            }
            return true;
        }

        protected override void OnUnitCompleted()
        {
            _nextFinger++;
        }
    }
}
