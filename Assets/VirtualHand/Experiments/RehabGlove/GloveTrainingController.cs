// Rehab glove module r11: the training-task mount. Drives the r8/r10
// task engines (grasp/release, single-finger, pinch, bimanual) from
// the live GloveRehabRuntime pipeline frames — the scene-side half of
// module 4. One task is active at a time; the operator picks the type
// and the assessed hand; progress and state surface for the HUD.
//
// Lane-neutral like the engines themselves: tasks score motion, the
// frames that feed them keep their own lanes. Descriptive software
// scoring only; no patient data, no clinical claim.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public enum GloveTrainingTaskType
    {
        GraspRelease = 0, // 握球/松球
        SingleFinger = 1, // 单指训练
        Pinch = 2,        // 捏取
        CupHold = 3,      // 抓握水杯（区间带保持）
    }

    [DefaultExecutionOrder(16)] // after runtime (10) & assessment (15)
    public sealed class GloveTrainingController : MonoBehaviour
    {
        public GloveRehabRuntime runtime;

        public GloveTrainingTaskType taskType =
            GloveTrainingTaskType.GraspRelease;
        [Tooltip("The hand doing the training (bimanual uses both).")]
        public SeatedHandSide trainingHand = SeatedHandSide.Right;

        [Range(1, 10)] public int reps = 3;
        [Range(0.2f, 3f)] public float holdSeconds = 1f;

        [Tooltip("Grasp zone: mean bend at/above this counts as gripping.")]
        [Range(0.3f, 0.9f)] public float graspBend = 0.6f;
        [Tooltip("Release zone: mean bend at/below this counts as " +
                 "opened. Keep above the EMA floor of the active " +
                 "motion (~0.26 for trigger-fist at α=0.35).")]
        [Range(0.1f, 0.5f)] public float releaseBend = 0.35f;

        GloveTaskBase _singleHandTask;
        GloveBimanualTask _bimanualTask;
        GloveFrame _scratch;
        double _lastTimeS = double.NaN;
        bool _started;

        public GloveTaskState State => _singleHandTask != null
            ? _singleHandTask.State
            : (_bimanualTask != null
                ? _bimanualTask.State
                : GloveTaskState.Waiting);

        /// <summary>The active single-hand engine, when one is running.</summary>
        public GloveTaskBase ActiveTask => _singleHandTask;

        /// <summary>0..1 completion of the active task.</summary>
        public float Progress => _singleHandTask != null
            ? _singleHandTask.Progress
            : (_bimanualTask != null ? _bimanualTask.Progress : 0f);

        public int UnitsCompleted => _singleHandTask != null
            ? _singleHandTask.UnitsCompleted
            : (_bimanualTask != null ? _bimanualTask.RepsCompleted : 0);

        /// <summary>(Re)creates the configured task. Call on type or
        /// parameter changes; Update feeds whichever engine exists.</summary>
        public void ResetTask()
        {
            switch (taskType)
            {
                case GloveTrainingTaskType.GraspRelease:
                    _singleHandTask = new GloveGraspTask(trainingHand,
                        reps, graspBend, releaseBend, holdSeconds);
                    break;
                case GloveTrainingTaskType.SingleFinger:
                    _singleHandTask = new GloveSingleFingerTask(
                        trainingHand, holdSeconds: holdSeconds);
                    break;
                case GloveTrainingTaskType.Pinch:
                    _singleHandTask = new GlovePinchTask(trainingHand,
                        reps, holdSeconds: holdSeconds);
                    break;
                case GloveTrainingTaskType.CupHold:
                    _singleHandTask = new GloveCupTask(trainingHand,
                        reps, holdSeconds: holdSeconds);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(taskType));
            }
            _bimanualTask = null;
            _lastTimeS = double.NaN;
            _started = true;
        }

        /// <summary>Switches to the bilateral engine (双手协作). Both
        /// hands train; the runtime must mirror or the player drives
        /// both gloves.</summary>
        public void ResetBimanualTask(float symmetryTolerance = 0.15f)
        {
            _bimanualTask = new GloveBimanualTask(trainingHand, reps,
                symmetryTolerance: symmetryTolerance,
                holdSeconds: holdSeconds);
            _singleHandTask = null;
            _lastTimeS = double.NaN;
            _started = true;
        }

        /// <summary>Feeds the runtime's latest pipeline frame(s) into
        /// the active engine. Update() calls this after the runtime
        /// tick; tests call it directly with a synthetic clock.</summary>
        public void TickTraining(double timeS)
        {
            if (!_started || runtime == null) return;
            if (!double.IsNaN(_lastTimeS) && timeS <= _lastTimeS) return;
            _lastTimeS = timeS;

            if (_singleHandTask != null)
            {
                if (!runtime.TryGetBends(trainingHand, out var bends))
                    return;
                _singleHandTask.Update(MakeFrame(timeS, trainingHand,
                    bends));
            }
            else if (_bimanualTask != null)
            {
                if (runtime.TryGetBends(SeatedHandSide.Left, out var left))
                    _bimanualTask.Observe(MakeFrame(timeS,
                        SeatedHandSide.Left, left));
                if (runtime.TryGetBends(SeatedHandSide.Right,
                        out var right))
                    _bimanualTask.Observe(MakeFrame(timeS,
                        SeatedHandSide.Right, right));
            }
        }

        void Update() => TickTraining(Time.timeAsDouble);

        static GloveFrame MakeFrame(double timeS, SeatedHandSide hand,
            float[] bends)
        {
            var frame = new GloveFrame
            {
                Hand = hand,
                TimeS = timeS,
                Provenance = GloveProvenance.Estimated,
                SourceId = "training",
                Bend = new float[GloveFingers.Count],
            };
            for (var f = 0; f < GloveFingers.Count; f++)
                frame.Bend[f] = bends[f];
            return frame;
        }
    }

}
