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

        static readonly int[] AllFingers = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 };
        static readonly int[] Thumbs = { 0, 1, 2 };
        static readonly int[] IndexFinger = { 3, 4, 5 };
        static readonly int[] MiddleFinger = { 6, 7, 8 };
        static readonly int[] RingFinger = { 9, 10, 11 };
        static readonly int[] LittleFinger = { 12, 13, 14 };

        /// <summary>Flat hand: everything extended (hook-fist start pose).</summary>
        public static HandExercisePattern FlatHand() =>
            Flexion("flat_hand", AllFingers, 0f, 0f);

        /// <summary>Hook fist: MCPs extended, IPs flexed (intrinsic-plus).</summary>
        public static HandExercisePattern HookFist() =>
            Flexion("hook_fist", AllFingers, 0f, 1f);

        /// <summary>Full fist: every finger channel fully flexed.</summary>
        public static HandExercisePattern FullFist() =>
            Flexion("full_fist", AllFingers, 0f, 1f);

        /// <summary>Table hand: MCPs flexed, IPs extended.</summary>
        public static HandExercisePattern TableHand() =>
            Flexion("table_hand", AllFingers, 0f, 0.5f);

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
