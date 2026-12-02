using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 6): the concrete scene-side contact SOURCE that
    /// the class documentation previously referenced only as a phantom
    /// ("VirtualKeyboardLabSceneBuilder"). This component lives IN the
    /// VirtualKeyboardLab scene next to the KeyboardContactIngress and
    /// generates Host-confirmed contact events from positioned board-local
    /// probe points (the scene builder role, realized).
    ///
    /// The driver replays a scripted probe plan: each step positions a
    /// fingertip at a key's board-local center (via KeyboardLab.KeyCenterMeters,
    /// the frozen 19 mm contract), emits HandleContactDown/Up on the
    /// ingress and mirrors the episode ids so the ingest path is exercised
    /// exactly as a runtime Host would drive it. No direct buffer writes.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Keyboard Lab Scene Driver")]
    [DisallowMultipleComponent]
    public sealed class KeyboardLabSceneDriver : MonoBehaviour
    {
        /// <summary>One scripted probe step (a single key press).</summary>
        [System.Serializable]
        public struct ProbeStep
        {
            [Tooltip("Letter this probe intends to press.")]
            public char Key;
            [Tooltip("Fingertip that performs the press.")]
            public KeyboardLab.Finger Finger;
        }

        [Tooltip("Board transform carrying the canonical keyboard (board-local space).")]
        public Transform board;

        [Tooltip("Ingress that owns the episode lifecycle and the text buffer.")]
        public KeyboardContactIngress ingress;

        [Tooltip("Scripted press plan (defaults to the A-Z home-row drill when empty).")]
        public ProbeStep[] plan = System.Array.Empty<ProbeStep>();

        private long nextEpisodeId = 100;
        private int executedSteps;

        /// <summary>Steps already executed in this session.</summary>
        public int ExecutedSteps { get { return executedSteps; } }

        private void Awake()
        {
            if (plan == null || plan.Length == 0)
            {
                plan = DefaultPlan();
            }
        }

        /// <summary>
        /// Builds the default drill: every expected letter pressed once with
        /// its standard touch-typing finger, positioned at the key center.
        /// </summary>
        public static ProbeStep[] DefaultPlan()
        {
            var letters = (IReadOnlyCollection<char>)KeyboardLab.ExpectedLetters;
            var steps = new List<ProbeStep>(letters.Count);
            foreach (var c in letters)
            {
                steps.Add(new ProbeStep { Key = c, Finger = KeyboardLab.FingerFor(c) });
            }
            return steps.ToArray();
        }

        /// <summary>
        /// Executes the next scripted step: positions the fingertip at the
        /// key's board-local center and drives Down/Up through the ingress.
        /// Returns false when the plan is exhausted. (The plan lazily
        /// defaults to the A-Z drill — Awake does not run on edit-mode
        /// serialized components.)
        /// </summary>
        public bool ExecuteNextStep()
        {
            if (plan == null || plan.Length == 0)
            {
                plan = DefaultPlan();
            }
            if (executedSteps >= plan.Length)
            {
                return false;
            }
            var step = plan[executedSteps];
            char key = char.ToUpperInvariant(step.Key);
            Vector2 center = KeyboardLab.KeyCenterMeters(key);
            // z = 0: the probe rests on the board plane (slab normal depth 0).
            var boardLocal = new Vector3(center.x, center.y, 0f);

            long episodeId = ++nextEpisodeId;
            // Host-confirmed contact: the ingress re-classifies the probe
            // through the canonical seam; the declared key must agree.
            ingress.HandleContactDown(episodeId, step.Finger, key, boardLocal);
            ingress.HandleContactUp(episodeId, step.Finger);
            executedSteps++;
            return true;
        }

        /// <summary>Executes the whole plan (edit-mode / batch friendly).</summary>
        public void ExecutePlan()
        {
            while (ExecuteNextStep())
            {
            }
        }

        /// <summary>Resets driver and ingress state (a new session).</summary>
        public void ResetSession()
        {
            nextEpisodeId = 100;
            executedSteps = 0;
            ingress.ResetSession();
        }
    }
}
