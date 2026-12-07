using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// Parameterized target/trajectory templates for basic hand exercises:
    /// flat hand, hook fist, full fist, table hand, single- or multi-finger
    /// flexion/extension, and sequential thumb-to-finger opposition.
    /// These are continuous configuration targets — never skeletal animation
    /// and never an automatic substitute for the user's own movement.
    /// </summary>
    public sealed class HandExercisePattern
    {
        /// <summary>Frozen 0..19 control index of every driven channel.</summary>
        public IReadOnlyList<int> Channels => _channels;
        readonly int[] _channels;

        /// <summary>Normalized target value per channel at the pattern's open pose.</summary>
        public IReadOnlyList<float> OpenTarget => _open;
        readonly float[] _open;

        /// <summary>Normalized target value per channel at the pattern's closed pose.</summary>
        public IReadOnlyList<float> ClosedTarget => _closed;
        readonly float[] _closed;

        public string PatternId { get; }

        HandExercisePattern(string patternId, int[] channels, float[] open, float[] closed)
        {
            if (string.IsNullOrWhiteSpace(patternId))
                throw new ArgumentException("pattern id is required", nameof(patternId));
            if (channels == null || channels.Length == 0)
                throw new ArgumentException("at least one channel is required", nameof(channels));
            if (open == null || closed == null ||
                open.Length != channels.Length || closed.Length != channels.Length)
                throw new ArgumentException(
                    "open/closed targets must be parallel to the channel list");

            for (int i = 0; i < channels.Length; i++)
            {
                if (channels[i] < 0 || channels[i] >= 20)
                    throw new ArgumentOutOfRangeException(nameof(channels),
                        "channels must be inside the frozen 0..19 control index");
                if (float.IsNaN(open[i]) || float.IsInfinity(open[i])
                    || float.IsNaN(closed[i]) || float.IsInfinity(closed[i]))
                    throw new ArgumentOutOfRangeException(nameof(open),
                        "targets are finite normalized 0..1 commands");
                if (open[i] < 0f || open[i] > 1f || closed[i] < 0f || closed[i] > 1f)
                    throw new ArgumentOutOfRangeException(nameof(open),
                        "targets are normalized 0..1 commands");
            }

            PatternId = patternId;
            _channels = (int[])channels.Clone();
            _open = (float[])open.Clone();
            _closed = (float[])closed.Clone();
        }

        /// <summary>
        /// Interpolated target pose at phase 0..1 (0 = open, 1 = closed).
        /// Continuous in phase so the caller can drive it by time, cadence or
        /// the difficulty policy.
        /// </summary>
        public float[] TargetAt(float phase)
        {
            float t = phase;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            var target = new float[_channels.Length];
            for (int i = 0; i < target.Length; i++)
                target[i] = _open[i] + (_closed[i] - _open[i]) * t;
            return target;
        }

        static HandExercisePattern Flexion(string id, int[] channels, float openValue, float closedValue)
        {
            var open = new float[channels.Length];
            var closed = new float[channels.Length];
            for (int i = 0; i < channels.Length; i++)
            {
                open[i] = openValue;
                closed[i] = closedValue;
            }
            return new HandExercisePattern(id, channels, open, closed);
        }

        // H17-123 (frozen HandJointLab.ControlLabels): the 20-control
        // contract is Thumb MCP/PIP/DIP/Opposition (0..3), then Index/
        // Middle/Ring/Little MCP/PIP/DIP/Spread groups at (f+1)*4. The
        // flexion channels are therefore 0,1,2 (thumb) and 4,5,6 /
        // 8,9,10 / 12,13,14 / 16,17,18 (the four fingers' MCP/PIP/DIP):
        // index 14 is RING DIP and index 18 is LITTLE DIP (review
        // hour1845 — the earlier "14 = Little DIP" wording here was
        // wrong; the ControlLabels are the authority).
        static readonly int[] Thumbs = { 0, 1, 2 };
        static readonly int[] IndexFinger = { 4, 5, 6 };
        static readonly int[] MiddleFinger = { 8, 9, 10 };
        static readonly int[] RingFinger = { 12, 13, 14 };
        static readonly int[] LittleFinger = { 16, 17, 18 };
        static readonly int[] AllFingers =
            { 0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14, 16, 17, 18 };
        static readonly int[] McpChannels = { 0, 4, 8, 12, 16 };
        static readonly int[] PipChannels = { 1, 5, 9, 13, 17 };
        static readonly int[] DipChannels = { 2, 6, 10, 14, 18 };

        /// <summary>
        /// Flat hand: every flexion channel extended (0 at every phase) —
        /// the hook-fist start pose.
        /// </summary>
        public static HandExercisePattern FlatHand() =>
            Flexion("flat_hand", AllFingers, 0f, 0f);

        /// <summary>
        /// Hook fist: MCPs stay extended while PIPs and DIPs curl fully —
        /// the claw/hook position. Anatomically DISTINCT from
        /// intrinsic-plus (which is the opposite: MCPs flexed with the
        /// interossei/lumbricals keeping the IP joints extended — the
        /// table-hand position below).
        /// </summary>
        public static HandExercisePattern HookFist() =>
            ByJointGroup("hook_fist", McpOpen: 0f, PipClosed: 1f, DipClosed: 1f);

        /// <summary>Full fist: every finger joint channel fully flexed.</summary>
        public static HandExercisePattern FullFist() =>
            ByJointGroup("full_fist", McpOpen: 0f, PipClosed: 1f, DipClosed: 1f,
                McpClosed: 1f);

        /// <summary>
        /// Table hand: MCPs flexed halfway, IPs stay extended (the hand
        /// flat on the table lifting only at the knuckles) — the safe
        /// approximation of the intrinsic-plus safe position.
        /// </summary>
        public static HandExercisePattern TableHand() =>
            ByJointGroup("table_hand", McpOpen: 0f, PipClosed: 0f, DipClosed: 0f,
                McpClosed: 0.5f);

        /// <summary>
        /// H17-123: builds a whole-hand gesture by joint group so the four
        /// named therapeutic movements get distinct anatomical signatures.
        /// The thumb follows the same MCP/IP scheme (channels 0,1,2).
        /// </summary>
        static HandExercisePattern ByJointGroup(
            string id, float McpOpen, float PipClosed, float DipClosed,
            float McpClosed = 0f)
        {
            var channels = AllFingers;
            var open = new float[channels.Length];
            var closed = new float[channels.Length];
            for (int i = 0; i < channels.Length; i++)
            {
                int c = channels[i];
                float closedValue;
                if (c == 0 || c == 4 || c == 8 || c == 12 || c == 16)
                    closedValue = McpClosed;                     // MCP chain
                else if (c == 1 || c == 5 || c == 9 || c == 13 || c == 17)
                    closedValue = PipClosed;                     // PIP chain
                else
                    closedValue = DipClosed;                     // DIP chain
                open[i] = McpOpen;
                closed[i] = closedValue;
            }
            return new HandExercisePattern(id, channels, open, closed);
        }

        /// <summary>Single finger flexion/extension by finger name.</summary>
        public static HandExercisePattern SingleFinger(string finger)
        {
            int[] channels;
            switch ((finger ?? string.Empty).ToLowerInvariant())
            {
                case "index": channels = IndexFinger; break;
                case "middle": channels = MiddleFinger; break;
                case "ring": channels = RingFinger; break;
                case "little": channels = LittleFinger; break;
                default:
                    throw new ArgumentException(
                        "unknown finger: use index/middle/ring/little", nameof(finger));
            }
            return Flexion("single_" + finger.ToLowerInvariant(), channels, 0f, 1f);
        }

        /// <summary>
        /// Multi-finger combination: exactly the named fingers flex together.
        /// </summary>
        public static HandExercisePattern CombinedFingers(params string[] fingers)
        {
            if (fingers == null || fingers.Length == 0)
                throw new ArgumentException("name at least one finger", nameof(fingers));
            var channels = new List<int>();
            foreach (string finger in fingers)
            {
                var pattern = SingleFinger(finger);
                foreach (int channel in pattern._channels)
                    if (!channels.Contains(channel))
                        channels.Add(channel);
            }
            channels.Sort();
            return Flexion("combined_" + string.Join("_", fingers),
                channels.ToArray(), 0f, 1f);
        }

        /// <summary>
        /// Sequential thumb-to-finger opposition targets. Each returned step
        /// drives only the thumb plus one target finger, in index-middle-
        /// ring-little order; stepping through the sequence yields one
        /// opposition repetition per finger.
        /// </summary>
        public static IReadOnlyList<HandExercisePattern> ThumbOppositionSequence()
        {
            return new[]
            {
                Oppose("oppose_index", IndexFinger),
                Oppose("oppose_middle", MiddleFinger),
                Oppose("oppose_ring", RingFinger),
                Oppose("oppose_little", LittleFinger),
            };
        }

        static HandExercisePattern Oppose(string id, int[] finger)
        {
            var channels = new int[Thumbs.Length + finger.Length];
            var open = new float[channels.Length];
            var closed = new float[channels.Length];
            for (int i = 0; i < Thumbs.Length; i++)
            {
                channels[i] = Thumbs[i];
                open[i] = 0f;
                closed[i] = 1f;
            }
            for (int i = 0; i < finger.Length; i++)
            {
                channels[Thumbs.Length + i] = finger[i];
                open[Thumbs.Length + i] = 0f;
                closed[Thumbs.Length + i] = 0.5f;
            }
            return new HandExercisePattern(id, channels, open, closed);
        }
    }
}
