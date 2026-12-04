using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>Training-mode dimension: who drives the movement.</summary>
    public enum RehabTrainingMode
    {
        Active,
        Mirror,
        Guided,
        AssistOnDemand,
        PassiveObservation,
    }

    /// <summary>
    /// Finger-control dimension, orthogonal to <see cref="RehabTrainingMode"/>:
    /// how the 20 channels are produced, never who authorized them.
    /// </summary>
    public enum FingerControlProfileKind
    {
        /// <summary>Only proven per-joint channels open, hard limits preserved.</summary>
        Independent,
        /// <summary>Uses the accepted H02-106 natural coupling basis.</summary>
        NaturalCoupled,
        /// <summary>Per-side/joint configured ROM and velocity ceilings.</summary>
        RestrictedActive,
    }

    /// <summary>Baseline-side of the exercised hand.</summary>
    public enum RehabSide
    {
        Left,
        Right,
        Both,
    }

    /// <summary>
    /// One reusable rehabilitation exercise configuration: target pattern,
    /// side, dose and the difficulty policy envelope. The profile is a
    /// CONFIGURED_SOFTWARE_PROFILE — a declaration of the configured intent,
    /// never an individual clinical measurement.
    /// </summary>
    public sealed class RehabExerciseProfile
    {
        public string ProfileId { get; }
        public string DisplayName { get; }
        public HandExercisePattern Pattern { get; }
        public RehabSide Side { get; }
        public RehabTrainingMode TrainingMode { get; }
        public FingerControlProfileKind FingerControl { get; }

        /// <summary>Repetitions per set prescribed by the configuration.</summary>
        public int Repetitions { get; }
        /// <seconds>Target hold time per repetition, in seconds.</seconds>
        public float HoldSeconds { get; }
        /// <seconds>Rest between sets, in seconds.</seconds>
        public float RestSeconds { get; }
        /// <summary>Repetitions per minute for continuous patterns.</summary>
        public float CadencePerMinute { get; }

        /// <summary>
        /// Difficulty policy bounds. The policy may move the target
        /// precision/speed/duration inside [min, max]; it can never widen ROM
        /// or raise assistance authority beyond this configuration.
        /// </summary>
        public float DifficultyMin { get; }
        public float DifficultyMax { get; }

        /// <summary>Configured per-channel ROM override (normalized units); may be empty.</summary>
        public IReadOnlyDictionary<int, (float min, float max)> ChannelRomOverrides => _romOverrides;
        readonly Dictionary<int, (float, float)> _romOverrides =
            new Dictionary<int, (float, float)>();

        public RehabExerciseProfile(string profileId, string displayName,
            HandExercisePattern pattern, RehabSide side,
            RehabTrainingMode trainingMode, FingerControlProfileKind fingerControl,
            int repetitions, float holdSeconds, float restSeconds,
            float cadencePerMinute, float difficultyMin, float difficultyMax)
        {
            if (string.IsNullOrWhiteSpace(profileId))
                throw new ArgumentException("profile id is required", nameof(profileId));
            if (pattern == null)
                throw new ArgumentNullException(nameof(pattern));
            if (repetitions <= 0)
                throw new ArgumentOutOfRangeException(nameof(repetitions),
                    "dose must prescribe at least one repetition");
            // r2 (review): NaN/Infinity poison dose state — every float
            // input is checked for finiteness before any range comparison
            // (NaN fails all range checks and would silently construct).
            if (!Finite(holdSeconds) || !Finite(restSeconds))
                throw new ArgumentOutOfRangeException(nameof(holdSeconds),
                    "hold/rest must be finite");
            if (!Finite(cadencePerMinute) || !Finite(difficultyMin) || !Finite(difficultyMax))
                throw new ArgumentOutOfRangeException(nameof(cadencePerMinute),
                    "cadence and difficulty envelope must be finite");
            if (holdSeconds < 0f || restSeconds < 0f)
                throw new ArgumentOutOfRangeException(nameof(holdSeconds),
                    "hold/rest must be non-negative");
            if (cadencePerMinute <= 0f)
                throw new ArgumentOutOfRangeException(nameof(cadencePerMinute),
                    "cadence must be positive");
            if (difficultyMin < 0f || difficultyMax < difficultyMin)
                throw new ArgumentOutOfRangeException(nameof(difficultyMax),
                    "difficulty envelope must satisfy 0 <= min <= max");

            ProfileId = profileId;
            DisplayName = displayName ?? profileId;
            Pattern = pattern;
            Side = side;
            TrainingMode = trainingMode;
            FingerControl = fingerControl;
            Repetitions = repetitions;
            HoldSeconds = holdSeconds;
            RestSeconds = restSeconds;
            CadencePerMinute = cadencePerMinute;
            DifficultyMin = difficultyMin;
            DifficultyMax = difficultyMax;
        }

        /// <summary>
        /// Restricts one channel's ROM for this exercise. The override can
        /// only narrow the global limits; the caller must clamp against the
        /// runtime <c>JointCommandLimits</c> before composing.
        /// </summary>
        public RehabExerciseProfile WithChannelRom(int channel, float min, float max)
        {
            if (channel < 0 || channel >= 20)
                throw new ArgumentOutOfRangeException(nameof(channel),
                    "channel must be inside the frozen 0..19 control index");
            if (!Finite(min) || !Finite(max))
                throw new ArgumentOutOfRangeException(nameof(max),
                    "channel ROM override bounds must be finite");
            if (max < min)
                throw new ArgumentOutOfRangeException(nameof(max),
                    "channel ROM override must satisfy min <= max");
            _romOverrides[channel] = (min, max);
            return this;
        }

        /// <summary>
        /// Clamps a policy request into this profile's configured envelope.
        /// A non-finite request is refused rather than silently clamped:
        /// NaN fails every comparison and would poison the dose state.
        /// </summary>
        public float ClampDifficulty(float requested)
        {
            if (!Finite(requested))
                throw new ArgumentOutOfRangeException(nameof(requested),
                    "difficulty request must be finite");
            float value = requested;
            if (value < DifficultyMin) value = DifficultyMin;
            if (value > DifficultyMax) value = DifficultyMax;
            return value;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
