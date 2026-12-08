using System;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// Records an exercise session's dose (repetitions, holds, pauses) against
    /// the configured profile. Every record is provenance-tagged as
    /// CONFIGURED_SOFTWARE_PROFILE: the session measures what the software
    /// prescribed and what the pipeline accepted — never an individual
    /// clinical measurement of the patient.
    /// </summary>
    public sealed class RehabSessionRecorder
    {
        public const string SessionProvenance = "CONFIGURED_SOFTWARE_PROFILE";

        /// <summary>Frozen repetition states within one set.</summary>
        public enum RepetitionPhase
        {
            Idle,
            Closing,
            Holding,
            Resting,
        }

        readonly RehabExerciseProfile _profile;
        readonly int _repetitions;

        RepetitionPhase _phase;
        int _completedRepetitions;
        int _completedSets;
        float _phaseElapsedS;
        float _sessionElapsedS;
        float _activeElapsedS;
        float _pausedElapsedS;
        int _pauseCount;
        bool _paused;

        /// <summary>Stable wall-order index of the recorded session.</summary>
        public string SessionId { get; }
        public string ProfileId => _profile.ProfileId;
        public RepetitionPhase Phase => _phase;
        public int CompletedRepetitions => _completedRepetitions;
        public int CompletedSets => _completedSets;
        public float SessionElapsedS => _sessionElapsedS;
        public float ActiveElapsedS => _activeElapsedS;
        public float PausedElapsedS => _pausedElapsedS;
        public int PauseCount => _pauseCount;
        public bool IsPaused => _paused;
        public float Difficulty { get; private set; }

        public RehabSessionRecorder(RehabExerciseProfile profile, string sessionId)
        {
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            SessionId = string.IsNullOrWhiteSpace(sessionId)
                ? throw new ArgumentException("session id is required", nameof(sessionId))
                : sessionId;
            _repetitions = profile.Repetitions;
            Difficulty = profile.ClampDifficulty(profile.DifficultyMin);
        }

        /// <summary>
        /// Advances the session by <paramref name="dt"/> seconds. Dose
        /// accounting only advances while the session is not paused. Returns
        /// true exactly once per completed repetition. A non-finite dt is
        /// refused: NaN/Infinity would poison the elapsed/dose accumulators.
        /// Rework 3 (hour18 counterexample): the RESULTING sums are
        /// prevalidated too — two finite-but-huge deltas (e.g.
        /// float.MaxValue twice) overflow a float accumulator to Infinity,
        /// so each sum this call would write is checked first and an
        /// overflowing dt is refused with the state fully preserved.
        /// </summary>
        public bool Step(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt))
                throw new ArgumentOutOfRangeException(nameof(dt),
                    "dt must be finite");
            if (dt < 0f)
                throw new ArgumentOutOfRangeException(nameof(dt), "dt must be non-negative");
            if (!SumStaysFinite(_sessionElapsedS, dt))
                throw new ArgumentOutOfRangeException(nameof(dt),
                    "dt would overflow the session elapsed accumulator; state unchanged");
            if (_paused)
            {
                if (!SumStaysFinite(_pausedElapsedS, dt))
                    throw new ArgumentOutOfRangeException(nameof(dt),
                        "dt would overflow the paused elapsed accumulator; state unchanged");
            }
            else
            {
                if (!SumStaysFinite(_activeElapsedS, dt))
                    throw new ArgumentOutOfRangeException(nameof(dt),
                        "dt would overflow the active elapsed accumulator; state unchanged");
                if (!SumStaysFinite(_phaseElapsedS, dt))
                    throw new ArgumentOutOfRangeException(nameof(dt),
                        "dt would overflow the phase elapsed accumulator; state unchanged");
            }
            _sessionElapsedS += dt;
            if (_paused)
            {
                _pausedElapsedS += dt;
                return false;
            }
            _activeElapsedS += dt;
            _phaseElapsedS += dt;

            switch (_phase)
            {
                case RepetitionPhase.Idle:
                    _phase = RepetitionPhase.Closing;
                    _phaseElapsedS = 0f;
                    break;
                case RepetitionPhase.Closing:
                    if (_phaseElapsedS >= HoldSecondsTarget())
                    {
                        _phase = RepetitionPhase.Holding;
                        _phaseElapsedS = 0f;
                    }
                    break;
                case RepetitionPhase.Holding:
                    if (_phaseElapsedS >= HoldSecondsTarget())
                    {
                        _phase = RepetitionPhase.Resting;
                        _phaseElapsedS = 0f;
                        _completedRepetitions++;
                        if (_completedRepetitions % _repetitions == 0)
                            _completedSets++;
                        return true;
                    }
                    break;
                case RepetitionPhase.Resting:
                    if (_phaseElapsedS >= _profile.RestSeconds)
                    {
                        _phase = _completedRepetitions % _repetitions == 0
                            && _completedRepetitions > 0
                            ? RepetitionPhase.Idle
                            : RepetitionPhase.Closing;
                        _phaseElapsedS = 0f;
                    }
                    break;
                default:
                    throw new InvalidOperationException("unknown phase " + _phase);
            }
            return false;
        }

        static bool SumStaysFinite(float accumulator, float dt)
        {
            float sum = accumulator + dt;
            return !float.IsInfinity(sum) && !float.IsNaN(sum);
        }

        float HoldSecondsTarget()
        {
            // The difficulty policy may shorten the hold (harder = longer
            // hold) but never below the configured floor.
            float floor = _profile.DifficultyMin * _profile.HoldSeconds;
            float ceiling = _profile.HoldSeconds;
            float hold = ceiling - (Difficulty * (ceiling - floor));
            return Math.Max(0f, hold);
        }

        /// <summary>
        /// Applies a difficulty-policy decision. The request must be finite
        /// and is clamped to the profile's configured envelope; ROM and
        /// assistance authority are never touched.
        /// </summary>
        public void ApplyDifficultyPolicy(float requested)
        {
            Difficulty = _profile.ClampDifficulty(requested);
        }

        /// <summary>GLM-H17-136: the policy-facing variant — applies the
        /// clamped request and returns the resulting difficulty so a
        /// caller can detect envelope clamping. Same clamping contract
        /// as ApplyDifficultyPolicy; the request must be finite.</summary>
        public float ApplyDifficultyPolicyClamped(float requested)
        {
            Difficulty = _profile.ClampDifficulty(requested);
            return Difficulty;
        }

        /// <summary>GLM-H17-136: the profile's configured rest seconds,
        /// for policies that must enforce the PRESCRIBED rest window.</summary>
        public float ProfileRestSeconds => _profile.RestSeconds;

        /// <summary>Pause the dose accounting (manual or configured break).</summary>
        public void Pause()
        {
            if (_paused)
                return;
            _paused = true;
            _pauseCount++;
        }

        /// <summary>Resume after a pause.</summary>
        public void Resume()
        {
            _paused = false;
        }

        /// <summary>
        /// Serializable dose record for the session log. Provenance is always
        /// <see cref="SessionProvenance"/>.
        /// </summary>
        public RehabSessionRecord BuildRecord()
        {
            return new RehabSessionRecord
            {
                SessionId = SessionId,
                ProfileId = ProfileId,
                Provenance = SessionProvenance,
                TrainingMode = _profile.TrainingMode.ToString(),
                FingerControl = _profile.FingerControl.ToString(),
                PatternId = _profile.Pattern.PatternId,
                CompletedRepetitions = _completedRepetitions,
                CompletedSets = _completedSets,
                SessionElapsedS = _sessionElapsedS,
                ActiveElapsedS = _activeElapsedS,
                PausedElapsedS = _pausedElapsedS,
                PauseCount = _pauseCount,
                Difficulty = Difficulty,
            };
        }
    }

    /// <summary>One recorded session's dose summary (NDJSON-ready).</summary>
    public sealed class RehabSessionRecord
    {
        public string SessionId { get; set; }
        public string ProfileId { get; set; }
        public string Provenance { get; set; }
        public string TrainingMode { get; set; }
        public string FingerControl { get; set; }
        public string PatternId { get; set; }
        public int CompletedRepetitions { get; set; }
        public int CompletedSets { get; set; }
        public float SessionElapsedS { get; set; }
        public float ActiveElapsedS { get; set; }
        public float PausedElapsedS { get; set; }
        public int PauseCount { get; set; }
        public float Difficulty { get; set; }
    }
}
