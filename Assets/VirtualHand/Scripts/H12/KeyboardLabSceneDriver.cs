using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 7): scripted probe source for the keyboard lab.
    /// The legacy path drives the ingress directly (deterministic unit
    /// tests; never claims measured or Host-authorized contact events, and
    /// no live XR/device input is claimed).
    /// r14 (hb-20261202-2020): a SECOND, production route exists - with a
    /// bound joint-frame source the auto-drill submits REAL positioned
    /// probe frames through TrackedJointFrameSource.Submit, and the accepted
    /// authority route (link grant -> bridge consume) types the letters.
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

        [Tooltip("r14: joint-frame source of the production route. When bound, the auto-drill submits positioned probe frames through Submit - the REAL joint-frame seam - instead of touching the ingress directly.")]
        public TrackedJointFrameSource jointFrameSource;

        [Tooltip("r14: when set (and a joint-frame source is bound), Update runs the drill through the production Submit route.")]
        public bool autoDrill = false;

        [Tooltip("r14: seconds between two auto-drill frames (press/lift alternation).")]
        public float drillFrameSeconds = 0.2f;

        [Tooltip("r14: the side the production route submits for (Left is the lab default; the bound bridge mirrors it via BindSource).")]
        public SeatedHandSide jointFrameSide = SeatedHandSide.Left;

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

        private float _drillTimer;
        private bool _probeDown;
        private char _downKey;
        private KeyboardLab.Finger _downFinger;
        private double _productionClock;

        /// <summary>
        /// r14: the RUNTIME production loop of the lab drill. When an
        /// auto-drill is armed and a joint-frame source is bound, each tick
        /// submits AT MOST ONE joint frame through <see cref="TrackedJointFrameSource.Submit"/>:
        /// the declared fingertip pressed at the key center (Down frame), then
        /// the lifted probe one frame later (Up frame). The accepted authority
        /// route - KeyboardHostAuthorityLink (grant) and KeyboardContactBridge
        /// (ConsumeJointFrame) - flows from these real frames; the ingress is
        /// never touched directly in this mode.
        /// </summary>
        private void Update()
        {
            if (!autoDrill || jointFrameSource == null) return;
            _drillTimer -= Time.deltaTime;
            if (_drillTimer > 0f) return;
            _drillTimer = drillFrameSeconds;
            DrillTick();
        }

        /// <summary>
        /// r14: ONE drill frame through the production seam. When a probe is
        /// down, the frame LIFTS it (closing the episode); otherwise the next
        /// plan step is pressed. Returns true when a frame was submitted.
        /// EditMode tests call this directly (Update does not flow there).
        /// </summary>
        public bool DrillTick()
        {
            if (jointFrameSource == null) return false;
            if (plan == null || plan.Length == 0) plan = DefaultPlan();
            SeatedHandSide side = jointFrameSide;
            if (_probeDown)
            {
                SubmitProbeFrame(side, _downKey, pressed: false, finger: _downFinger);
                _probeDown = false;
                return true;
            }
            if (executedSteps >= plan.Length) return false;
            var step = plan[executedSteps];
            char key = char.ToUpperInvariant(step.Key);
            SubmitProbeFrame(side, key, pressed: true, finger: step.Finger);
            _probeDown = true;
            _downKey = key;
            _downFinger = step.Finger;
            executedSteps++;
            return true;
        }

        /// <summary>r14: tip slot (0..4 = thumb..little) of a letter finger on the given side; -1 when the finger belongs to the other hand.</summary>
        internal static int TipSlotFor(KeyboardLab.Finger finger, SeatedHandSide side)
        {
            int f = (int)finger;
            if (side == SeatedHandSide.Left)
                return (f >= 0 && f <= 3) ? 4 - f : -1;  // LeftPinky(0)->4 .. LeftIndex(3)->1
            return (f >= 4 && f <= 7) ? f - 3 : -1;      // RightIndex(4)->1 .. RightPinky(7)->4
        }

        /// <summary>r14: official joint ids of the five fingertips (slot 0..4 = thumb..little).</summary>
        internal static int TipJointId(int slot)
        {
            switch (slot)
            {
                case 0: return (int)TrackedJoint.ThumbTip;    // 6
                case 1: return (int)TrackedJoint.IndexTip;    // 11
                case 2: return (int)TrackedJoint.MiddleTip;   // 16
                case 3: return (int)TrackedJoint.RingTip;     // 21
                default: return (int)TrackedJoint.LittleTip;  // 26
            }
        }

        /// <summary>r14: submits ONE 26-joint frame whose declared tip rests on (pressed) or hovers above the key; every other joint is a typed invalid sample.</summary>
        private void SubmitProbeFrame(SeatedHandSide side, char key, bool pressed, KeyboardLab.Finger finger)
        {
            var samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = new TrackedJointSample { JointId = i + 1, Pose = Pose.identity, IsValid = false };

            int slot = TipSlotFor(finger, side);
            if (slot >= 0)
            {
                Vector2 center = KeyboardLab.KeyCenterMeters(key);
                // z = 0 rests on the board plane (pressed); the lift hovers a
                // clear decimeter above the 5 mm press seam.
                var boardLocal = new Vector3(center.x, center.y, pressed ? 0f : 0.1f);
                Vector3 world = board != null ? board.TransformPoint(boardLocal) : boardLocal;
                int jointId = TipJointId(slot);
                samples[jointId - 1] = new TrackedJointSample
                {
                    JointId = jointId,
                    Pose = new Pose(world, Quaternion.identity),
                    IsValid = true,
                };
            }

            // ONE producer clock, strictly monotonic across both sides.
            _productionClock += 0.02;
            jointFrameSource.Submit(samples, _productionClock, side);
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
