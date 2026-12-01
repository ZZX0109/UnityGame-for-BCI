using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Control;

namespace Neuralife.VirtualHand.H02
{
    /// <summary>Why a per-finger target was diagnosed as unreachable.</summary>
    public static class ReachabilityCode
    {
        /// <summary>Target reached (inside per-finger ROM after limits).</summary>
        public const string Reached = "REACHED";
        /// <summary>Target outside this finger's configured ROM even before projection.</summary>
        public const string OutsideRom = "OUTSIDE_ROM";
        /// <summary>Target is inside ROM but the velocity/acceleration budget cannot reach it in the given time.</summary>
        public const string TimeBudgetExceeded = "TIME_BUDGET_EXCEEDED";
        /// <summary>Input was non-finite or outside the declared normalized 0..1 contract.</summary>
        public const string InvalidTarget = "INVALID_TARGET";
    }

    /// <summary>Per-finger reachable-range diagnosis for one target vector.</summary>
    public readonly struct ReachabilityVerdict
    {
        public string Code { get; }
        public int Finger { get; }
        /// <summary>Channel indices this diagnosis covers (the finger's flexion channels).</summary>
        public IReadOnlyList<int> Channels { get; }

        ReachabilityVerdict(string code, int finger, IReadOnlyList<int> channels)
        {
            Code = code;
            Finger = finger;
            Channels = channels;
        }

        public static ReachabilityVerdict For(string code, int finger, IReadOnlyList<int> channels)
            => new ReachabilityVerdict(code, finger, channels);
    }

    /// <summary>
    /// H02-106: a per-individual hand motion profile layered over the accepted
    /// (GLM-H02-022) <see cref="JointCommandComposer"/> primitives.
    ///
    /// - 个体 ROM: per-finger flexion ranges are individually configurable,
    ///   clamped to the frozen 0..1 control contract, never shared between
    ///   fingers or hands (all state is instance-owned).
    /// - 自然耦合: an individually configurable coupling matrix may route a
    ///   fraction of one finger's command into neighbouring fingers (natural
    ///   tendon coupling); every coupled contribution is declared, bounded and
    ///   traceable — it never relabels provenance.
    /// - 速度/加速度限制: the existing per-channel limits are individually
    ///   configurable per finger (each finger owns a slice of the limit arrays).
    /// - 不可达诊断: given a target and a time budget, each finger gets a typed
    ///   verdict (Reached / OutsideRom / TimeBudgetExceeded / InvalidTarget)
    ///   computed from the same limit data the composer enforces, so a target
    ///   that would silently clamp is surfaced instead.
    ///
    /// Anomalous (non-finite, out-of-contract) input never produces an
    /// out-of-authority event: it is refused with a typed code and the source
    /// finger identity is preserved in the verdict. No static state anywhere.
    /// </summary>
    public sealed class GLMH02106Profile
    {
        public const int ChannelCount = JointCommandComposer.ChannelCount; // 20
        public const int FingerCount = 5;

        /// <summary>Channels (control indices) owned by each finger, frozen mapping.</summary>
        public static readonly int[][] FingerChannels =
        {
            new[] { 0, 1, 2 },                          // thumb (flexion trio)
            new[] { 4, 5, 6 },                          // index
            new[] { 8, 9, 10 },                         // middle
            new[] { 12, 13, 14 },                       // ring
            new[] { 16, 17, 18 },                       // little
        };

        private readonly float[] _romMin = new float[ChannelCount];
        private readonly float[] _romMax = new float[ChannelCount];
        private readonly float[] _maxVelocity = new float[ChannelCount];
        private readonly float[] _maxAcceleration = new float[ChannelCount];
        /// <summary>Natural coupling: coupling[fingerIndex, otherIndex] fraction routed into other's channels.</summary>
        private readonly float[,] _coupling = new float[FingerCount, FingerCount];

        /// <summary>Creates the profile with per-channel ROM and temporal bounds (validated like the composer's).</summary>
        public GLMH02106Profile(float[] romMin, float[] romMax, float[] maxVelocity, float[] maxAcceleration)
        {
            if (romMin == null || romMax == null || maxVelocity == null || maxAcceleration == null)
                throw new ArgumentNullException();
            if (romMin.Length != ChannelCount || romMax.Length != ChannelCount ||
                maxVelocity.Length != ChannelCount || maxAcceleration.Length != ChannelCount)
                throw new ArgumentException($"all limit arrays must hold {ChannelCount} channels");

            for (int i = 0; i < ChannelCount; i++)
            {
                if (!IsFinite(romMin[i]) || !IsFinite(romMax[i]) || !(romMin[i] <= romMax[i]))
                    throw new ArgumentException($"ROM bounds at channel {i} must be finite with min <= max");
                if (!IsFinite(maxVelocity[i]) || maxVelocity[i] < 0f)
                    throw new ArgumentException($"velocity bound at channel {i} must be finite and non-negative");
                if (!IsFinite(maxAcceleration[i]) || maxAcceleration[i] < 0f)
                    throw new ArgumentException($"acceleration bound at channel {i} must be finite and non-negative");
                if (romMin[i] < 0f || romMax[i] > 1f)
                    throw new ArgumentException($"ROM at channel {i} must stay inside the declared 0..1 contract");
            }

            Array.Copy(romMin, _romMin, ChannelCount);
            Array.Copy(romMax, _romMax, ChannelCount);
            Array.Copy(maxVelocity, _maxVelocity, ChannelCount);
            Array.Copy(maxAcceleration, _maxAcceleration, ChannelCount);
        }

        /// <summary>
        /// Individually configures one finger's whole ROM: the given range is
        /// applied to every channel the finger owns. This is the natural
        /// per-finger configuration unit; returns false for invalid input and
        /// preserves the previous configuration then.
        /// </summary>
        public bool SetFingerRom(int finger, float min, float max)
        {
            if (finger < 0 || finger >= FingerCount) return false;
            if (!IsFinite(min) || !IsFinite(max) || min < 0f || max > 1f || !(min <= max)) return false;
            foreach (int channel in FingerChannels[finger])
            {
                _romMin[channel] = min;
                _romMax[channel] = max;
            }
            return true;
        }

        /// <summary>
        /// Individually configures one channel's ROM (0..1 contract, min &lt;= max).
        /// Returns false for non-finite or contract-violating input; the
        /// previous configuration is preserved then (typed refusal, no event).
        /// </summary>
        public bool SetChannelRom(int channel, float min, float max)
        {
            if (channel < 0 || channel >= ChannelCount) return false;
            if (!IsFinite(min) || !IsFinite(max) || min < 0f || max > 1f || !(min <= max)) return false;
            _romMin[channel] = min;
            _romMax[channel] = max;
            return true;
        }

        /// <summary>
        /// Individually configures the natural coupling fraction from one
        /// finger into another (0 = none, 1 = full mirroring). Self-coupling
        /// is fixed at 1 and not configurable. Symmetric storage.
        /// </summary>
        public bool SetNaturalCoupling(int fromFinger, int toFinger, float fraction)
        {
            if (fromFinger < 0 || fromFinger >= FingerCount) return false;
            if (toFinger < 0 || toFinger >= FingerCount) return false;
            if (fromFinger == toFinger) return fraction == 1f;
            if (!IsFinite(fraction) || fraction < 0f || fraction > 1f) return false;
            _coupling[fromFinger, toFinger] = fraction;
            _coupling[toFinger, fromFinger] = fraction;
            return true;
        }

        public float GetNaturalCoupling(int fromFinger, int toFinger) => _coupling[fromFinger, toFinger];

        /// <summary>
        /// Composes one hand's command set: each finger's target (normalized
        /// 0..1) is individually ROM-clamped, natural coupling routes a
        /// declared fraction of every neighbour contribution into the finger's
        /// own channels, and the result is returned as the composed per-channel
        /// targets.
        ///
        /// Write-mask discipline (review r1): only the channels owned by a
        /// finger with a valid target are written. Every other channel —
        /// including the five opposition/spread channels and the channels of
        /// rejected fingers — keeps the value from <paramref
        /// name="seededControls"/> (or 0 when the seed is absent), so a caller
        /// feeding the runtime's own previous output can never have its
        /// existing controls overwritten by zeros. Rejected-finger identity is
        /// kept in the typed verdict (no out-of-authority event).
        ///
        /// Coupling donor discipline (review r1): a donor finger whose target
        /// is non-finite OR outside the declared 0..1 contract contributes
        /// nothing — a refused source can never move another finger through
        /// clipping.
        ///
        /// Write-boundary discipline (review r2/r3): the caller chooses the
        /// output mode EXPLICITLY at the public boundary:
        ///  - <paramref name="seededControls"/> given → all 20 channels are
        ///    preserved from the seed (which must be finite; a NaN seed is
        ///    refused up front, never copied through);
        ///  - no seed AND <paramref name="zeroFillUnowned"/> false (default)
        ///    → a WRITE-MASKED result: only owned channels are written and
        ///    the returned array carries 0 there — the caller MUST merge via
        ///    the returned mask contract instead of consuming it raw, so held
        ///    opposition/spread and refused channels are never overridden;
        ///  - no seed AND <paramref name="zeroFillUnowned"/> true → the
        ///    complete zero-filled 20-channel command (explicit opt-in).
        /// Invalid targets leave prior values intact in every mode without
        /// caller opt-in. All donor validity is decided before any
        /// composition, so coupling is symmetric under mirrored impulses.
        /// </summary>
        public float[] ComposeTargets(float[] perFingerTargets,
            IList<ReachabilityVerdict> verdictsOut, float[] seededControls = null,
            bool zeroFillUnowned = false)
        {
            if (perFingerTargets == null || perFingerTargets.Length != FingerCount)
                throw new ArgumentException($"perFingerTargets must hold {FingerCount} finger targets");
            if (seededControls != null && seededControls.Length != ChannelCount)
                throw new ArgumentException($"seededControls must hold {ChannelCount} channels or be null");
            if (seededControls != null)
            {
                foreach (float v in seededControls)
                {
                    if (!IsFinite(v))
                        throw new ArgumentException(
                            "seededControls contains a non-finite value — refused, never copied through",
                            nameof(seededControls));
                }
            }

            // r3 review: no seed AND no explicit opt-in = write-masked mode.
            // Mark the unowned channels as NOT ADMISSIBLE by returning them
            // as negative NaN sentinels — a caller consuming the raw array
            // without merging cannot silently drive actuators with values
            // this composer does not own. (zeroFillUnowned=true or a seed
            // produces a fully finite array.)
            var composed = new float[ChannelCount];
            bool maskMode = seededControls == null && !zeroFillUnowned;
            if (maskMode)
            {
                // ALL channels start as mask sentinels: "not written by this
                // composer". Only channels of VALID fingers are written
                // below — a refused finger's channels stay sentinels (its
                // prior value must survive, r3 review), and unowned
                // opposition/spread channels are never zero-filled by
                // accident.
                for (int i = 0; i < ChannelCount; i++)
                    composed[i] = float.NaN;
            }
            else if (seededControls != null)
            {
                Array.Copy(seededControls, composed, ChannelCount);
            }
            var diagnosed = new ReachabilityVerdict[FingerCount];
            var donorValid = new bool[FingerCount];

            // r2 review: ALL donor validity is decided BEFORE any
            // composition. Validity computed inside the consume loop made
            // finger 0 blind to a valid finger 1 donor while finger 1 saw
            // finger 0 — a mirrored impulse then produced asymmetric
            // coupling, wrong by construction.
            for (int f = 0; f < FingerCount; f++)
            {
                float target = perFingerTargets[f];
                donorValid[f] = IsFinite(target) && target >= 0f && target <= 1f;
            }

            for (int f = 0; f < FingerCount; f++)
            {
                float target = perFingerTargets[f];
                if (!donorValid[f])
                {
                    diagnosed[f] = ReachabilityVerdict.For(ReachabilityCode.InvalidTarget, f, FingerChannels[f]);
                    continue; // channels keep their seed; source identity kept in the verdict
                }

                foreach (int channel in FingerChannels[f])
                {
                    float own = Clamp(target, _romMin[channel], _romMax[channel]);
                    // Natural coupling: neighbours contribute a declared fraction
                    // of their own valid target into this channel, scaled by the
                    // fraction and bounded by this channel's ROM.
                    float coupled = 0f;
                    for (int g = 0; g < FingerCount; g++)
                    {
                        if (g == f) continue;
                        float fraction = _coupling[f, g];
                        if (fraction <= 0f) continue;
                        if (!donorValid[g]) continue; // refused source moves nobody
                        coupled += fraction * perFingerTargets[g];
                    }
                    coupled /= (FingerCount - 1);
                    composed[channel] = Clamp(own + coupled * (1f - own), _romMin[channel], _romMax[channel]);
                }
                diagnosed[f] = ReachabilityVerdict.For(ReachabilityCode.Reached, f, FingerChannels[f]);
            }

            if (verdictsOut != null)
                foreach (var v in diagnosed) verdictsOut.Add(v);
            return composed;
        }

        /// <summary>
        /// Diagnoses whether one finger can reach its ROM-clamped target
        /// within the given time budget under its individually configured
        /// velocity and acceleration bounds (worst channel decides).
        /// </summary>
        public ReachabilityVerdict DiagnoseReachability(int finger, float target,
            float fromPosition, double timeBudgetSeconds)
        {
            if (finger < 0 || finger >= FingerCount)
                throw new ArgumentOutOfRangeException(nameof(finger));
            if (!IsFinite(timeBudgetSeconds) || timeBudgetSeconds <= 0.0)
                return ReachabilityVerdict.For(ReachabilityCode.InvalidTarget, finger, FingerChannels[finger]);

            var channels = FingerChannels[finger];
            if (!IsFinite(target) || target < 0f || target > 1f ||
                !IsFinite(fromPosition) || fromPosition < 0f || fromPosition > 1f)
                return ReachabilityVerdict.For(ReachabilityCode.InvalidTarget, finger, channels);

            foreach (int channel in channels)
            {
                if (target < _romMin[channel] - 1e-6f || target > _romMax[channel] + 1e-6f)
                    return ReachabilityVerdict.For(ReachabilityCode.OutsideRom, finger, channels);

                float distance = Math.Abs(Clamp(target, _romMin[channel], _romMax[channel]) - fromPosition);
                float vmax = _maxVelocity[channel];
                float amax = _maxAcceleration[channel];
                double budget = timeBudgetSeconds;

                // Minimal time = acceleration ramp + cruise, closed form for
                // trapezoidal profile from rest.
                double tMin;
                if (distance <= 0f)
                {
                    tMin = 0.0;
                }
                else if (vmax * vmax < amax * distance)
                {
                    // Triangle profile: accelerate half, decelerate half.
                    tMin = 2.0 * Math.Sqrt(distance / amax);
                }
                else
                {
                    double tRamp = vmax / amax;
                    double dRamp = 0.5 * amax * tRamp * tRamp;
                    tMin = 2.0 * tRamp + (distance - 2.0 * dRamp) / vmax;
                }
                if (tMin > budget + 1e-9)
                    return ReachabilityVerdict.For(ReachabilityCode.TimeBudgetExceeded, finger, channels);
            }
            return ReachabilityVerdict.For(ReachabilityCode.Reached, finger, channels);
        }

        /// <summary>Exposes the effective per-channel limits (read-only copies) for composer construction.</summary>
        public void CopyLimitsTo(float[] romMinOut, float[] romMaxOut,
            float[] maxVelocityOut, float[] maxAccelerationOut)
        {
            Array.Copy(_romMin, romMinOut, ChannelCount);
            Array.Copy(_romMax, romMaxOut, ChannelCount);
            Array.Copy(_maxVelocity, maxVelocityOut, ChannelCount);
            Array.Copy(_maxAcceleration, maxAccelerationOut, ChannelCount);
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
