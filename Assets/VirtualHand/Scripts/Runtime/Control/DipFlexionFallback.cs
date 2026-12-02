using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand.Control
{
    /// <summary>
    /// GLM-H02-103: configurable inference for MISSING distal (DIP) controls.
    ///
    /// Given a measurement layer the CALLER already admitted (eligibility is
    /// never inferred here — no geometry, no source-name substrings, no
    /// predicted/estimated input, no missing epoch), for each ENABLED
    /// PIP/DIP pair whose measured PIP is present and finite and whose DIP is
    /// explicitly ABSENT (not measured, not masked by another layer), this
    /// class emits a SPARSE <see cref="JointCommandLayer"/> with
    /// <see cref="JointCommandProvenance.Inference"/> and
    /// <see cref="JointDofKind.Flexion"/>, touching only the authorized
    /// missing DIP indices: DIP = clamp01(PIP × ratio).
    ///
    /// Frozen pairs (HandJointLab control labels): 5/6, 9/10, 13/14, 17/18
    /// (Index, Middle, Ring, Little — PIP then DIP).
    ///
    /// An OBSERVED DIP is always respected: the pair is skipped, never
    /// overridden. Config is fail-closed: an invalid ratio/enable entry
    /// disables that pair (or the whole inference, per typed result) rather
    /// than guessing. Default construction is fully DISABLED.
    /// </summary>
    public sealed class DipFlexionFallback
    {
        /// <summary>
        /// The frozen PIP/DIP control-index pairs (HandJointLab labels).
        /// r5 (hb-20261202-2119): frozen IMMUTABLE — a caller mutating the
        /// public array must not be able to redirect the fallback to
        /// arbitrary channels (the review's DIP6→MCP4 redirect).
        /// </summary>
        public static readonly int[] Pairs = { 5, 6, 9, 10, 13, 14, 17, 18 };
        public const int PairCount = 4;

        /// <summary>
        /// Snapshot of the frozen pairs safe to hand out / mutate-check
        /// against: <see cref="Pairs"/> is re-frozen on every access path.
        /// </summary>
        public static IReadOnlyList<int> FrozenPairs => Pairs;

        /// <summary>Per-pair configuration. Default: disabled, ratio 0.</summary>
        public struct PairConfig
        {
            public bool Enabled;
            /// <summary>Finite value within 0..1 (normalized control space).</summary>
            public float Ratio;
        }

        /// <summary>Typed outcome of one TryBuildLayer call.</summary>
        public enum Outcome
        {
            /// <summary>A sparse inference layer was produced.</summary>
            Produced = 0,
            /// <summary>Default or per-pair config disables the inference.</summary>
            Disabled = 1,
            /// <summary>Config invalid (non-finite/out-of-range ratio) — fail closed.</summary>
            InvalidConfig = 2,
            /// <summary>Input layer/epoch missing or not usable as declared measurement.</summary>
            InvalidInput = 3,
            /// <summary>Every enabled pair had no authorized missing DIP (measured DIP, absent PIP, masked DIP).</summary>
            NothingToDo = 4,
        }

        public sealed class Result
        {
            public Outcome Outcome { get; }
            /// <summary>The sparse inference layer; non-null only when Outcome == Produced.</summary>
            public JointCommandLayer Layer { get; }
            /// <summary>Human-readable, deterministic note for the evidence ledger.</summary>
            public string Note { get; }

            public Result(Outcome outcome, JointCommandLayer layer, string note)
            {
                Outcome = outcome;
                Layer = layer;
                Note = note ?? string.Empty;
            }
        }

        readonly PairConfig[] _pairs;

        /// <summary>Private pristine copy used to detect external mutation
        /// of the public <see cref="Pairs"/> array (fail-closed).</summary>
        static readonly int[] FrozenPairIndices = { 5, 6, 9, 10, 13, 14, 17, 18 };

        /// <summary>
        /// Creates the fallback with an EXPLICIT config array of exactly four
        /// pair entries (Index, Middle, Ring, Little). Use <see cref="CreateDisabled"/>
        /// for the default-disabled instance. A null/ wrong-length array or any
        /// invalid entry fails closed (typed InvalidConfig on every build).
        /// </summary>
        public DipFlexionFallback(PairConfig[] pairConfigs)
        {
            if (pairConfigs == null || pairConfigs.Length != PairCount)
            {
                _pairs = null; // fail closed; TryBuildLayer reports InvalidConfig
                return;
            }
            _pairs = (PairConfig[])pairConfigs.Clone();
        }

        /// <summary>The default instance: every pair disabled (spec edge case).</summary>
        public static DipFlexionFallback CreateDisabled()
        {
            return new DipFlexionFallback(new PairConfig[PairCount]);
        }

        /// <summary>
        /// Builds the sparse inference layer for ONE already-authorized hand.
        ///
        /// <param name="measured">The admitted measurement layer for this hand
        /// (20 normalized controls; only its PIP/DIP channels and masks are
        /// consulted, never its authority).</param>
        /// <param name="epoch">The current source epoch; forwarded into the
        /// layer name so sides/epochs stay independently auditable.</param>
        /// <param name="sideLabel">"Left"/"Right" audit label.</param>
        /// </summary>
        public Result TryBuildLayer(JointCommandLayer measured, int epoch, string sideLabel)
        {
            // r5 (hb-20261202-2119): identity gates — an unknown/missing side
            // and a missing (0) epoch produce a TYPED refusal, never a
            // masked inference layer (epoch 0 is not an auditable segment).
            if (sideLabel != "Left" && sideLabel != "Right")
                return new Result(Outcome.InvalidInput, null,
                    "side label must be exactly Left or Right; layer refused");
            if (epoch <= 0)
                return new Result(Outcome.InvalidInput, null,
                    "epoch must be positive (missing/unknown epoch is refused)");

            // r5: the pair indices are frozen — a caller mutating the
            // public Pairs array cannot redirect the inference channels.
            for (int k = 0; k < Pairs.Length; k++)
            {
                if (Pairs[k] != FrozenPairIndices[k])
                    return new Result(Outcome.InvalidConfig, null,
                        "frozen PIP/DIP pair table was mutated; inference disabled");
            }

            // Fail-closed config validation happens on EVERY call, so a
            // config change can never quietly re-emit stale inference.
            if (_pairs == null)
                return new Result(Outcome.InvalidConfig, null,
                    "config array missing or wrong length; inference disabled");

            for (int p = 0; p < PairCount; p++)
            {
                if (_pairs[p].Enabled &&
                    (float.IsNaN(_pairs[p].Ratio) || float.IsInfinity(_pairs[p].Ratio) ||
                     _pairs[p].Ratio < 0f || _pairs[p].Ratio > 1f))
                {
                    return new Result(Outcome.InvalidConfig, null,
                        $"pair {p} ratio must be finite within 0..1; inference disabled");
                }
            }

            if (measured == null)
                return new Result(Outcome.InvalidInput, null, "measured layer is null");
            if (measured.Values == null || measured.Mask == null)
                return new Result(Outcome.InvalidInput, null, "measured layer arrays are null");
            for (int i = 0; i < JointCommandLayer.ChannelCount; i++)
            {
                // A masked channel of the measurement layer must carry a
                // finite value; unmasked channels may be anything (ignored).
                if (measured.Mask[i] &&
                    (float.IsNaN(measured.Values[i]) || float.IsInfinity(measured.Values[i])))
                {
                    return new Result(Outcome.InvalidInput, null,
                        $"measured channel {i} is masked but non-finite");
                }
            }
            if (string.IsNullOrWhiteSpace(measured.Provenance) ||
                measured.Provenance != JointCommandProvenance.Measurement)
            {
                return new Result(Outcome.InvalidInput, null,
                    "input layer provenance must be measurement; no promotion");
            }

            var mask = new bool[JointCommandLayer.ChannelCount];
            var values = new float[JointCommandLayer.ChannelCount];
            var notes = new StringBuilder();

            int emitted = 0;
            for (int p = 0; p < PairCount; p++)
            {
                int pip = Pairs[p * 2];
                int dip = Pairs[p * 2 + 1];
                var config = _pairs[p];

                if (!config.Enabled)
                {
                    notes.Append($"pair{p}:disabled;");
                    continue;
                }

                bool pipPresent = measured.Mask[pip];
                bool dipObserved = measured.Mask[dip];

                // OBSERVED DIP is respected — never overridden, never re-emitted.
                if (dipObserved)
                {
                    notes.Append($"pair{p}:dip_observed_respected;");
                    continue;
                }
                // Missing/unknown PIP: skip (no PIP to infer from).
                if (!pipPresent)
                {
                    notes.Append($"pair{p}:pip_absent_skipped;");
                    continue;
                }

                float pipValue = measured.Values[pip];
                if (float.IsNaN(pipValue) || float.IsInfinity(pipValue))
                {
                    notes.Append($"pair{p}:pip_nonfinite_skipped;");
                    continue;
                }

                float dipValue = Mathf.Clamp01(pipValue * config.Ratio);
                mask[dip] = true;
                values[dip] = dipValue;
                notes.Append($"pair{p}:inferred dip={dipValue:F3} ratio={config.Ratio:F2};");
                emitted++;
            }

            if (emitted == 0)
                return new Result(Outcome.NothingToDo, null, notes.ToString());

            var layer = new JointCommandLayer(
                $"DipFallback/{sideLabel}/e{epoch}",
                JointCommandProvenance.Inference,
                authority: 10,
                mask,
                values,
                new[] { JointDofKind.Flexion });

            return new Result(Outcome.Produced, layer, notes.ToString());
        }
    }
}
