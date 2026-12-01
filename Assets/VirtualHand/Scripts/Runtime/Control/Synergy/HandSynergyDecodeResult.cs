using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Control.Synergy
{
    /// <summary>
    /// Provenance tag for a decoder output. The three sources are kept
    /// distinct so shared-control consumers can always answer "what did the
    /// user ask for?" and "what did assistance add?" without ambiguity.
    /// Matches the H15 reference strings exactly.
    /// </summary>
    public enum SynergyOutputProvenance
    {
        /// <summary>Decoded user intent (<c>MODEL_PREDICTION</c> in the H15 reference).</summary>
        ModelPrediction = 0,

        /// <summary>Assistance command contribution (<c>ASSISTANCE_COMMAND</c>).</summary>
        AssistanceCommand = 1,

        /// <summary>Arbitrated final output (<c>FINAL_OUTPUT</c>).</summary>
        FinalOutput = 2,
    }

    /// <summary>
    /// The four separated decoder outputs plus their provenance, mirroring the
    /// H15 <c>DecodeResult</c> contract:
    ///
    ///   user_only                    - user intent decoded and projected into bounds
    ///   assistance_command           - assistance contribution, deliberately unclamped
    ///   final_output                 - arbitrate(user_only, assistance_command)
    ///   counterfactual_no_assistance - the SAME arbitration with authority 0
    ///
    /// Collapsing these into one vector would destroy the ability to audit a
    /// shared-control decision, so they are separate arrays, never aliased.
    /// </summary>
    public sealed class HandSynergyDecodeResult
    {
        /// <summary>Latent intent the caller supplied.</summary>
        public float[] Intent { get; }

        /// <summary>User intent decoded and projected into bounds. Provenance: <see cref="SynergyOutputProvenance.ModelPrediction"/>.</summary>
        public float[] UserOnly { get; }

        /// <summary>Provenance of <see cref="UserOnly"/>; always <see cref="SynergyOutputProvenance.ModelPrediction"/>.</summary>
        public SynergyOutputProvenance UserOnlyProvenance => SynergyOutputProvenance.ModelPrediction;

        /// <summary>Assistance contribution mapped through the basis; deliberately NOT clamped (it is a command increment, not an output). Provenance: <see cref="SynergyOutputProvenance.AssistanceCommand"/>.</summary>
        public float[] AssistanceCommand { get; }

        /// <summary>Provenance of <see cref="AssistanceCommand"/>; always <see cref="SynergyOutputProvenance.AssistanceCommand"/>.</summary>
        public SynergyOutputProvenance AssistanceProvenance => SynergyOutputProvenance.AssistanceCommand;

        /// <summary>Arbitrated output that should be sent to the rig driver. Provenance: <see cref="SynergyOutputProvenance.FinalOutput"/>.</summary>
        public float[] FinalOutput { get; }
        public SynergyOutputProvenance FinalOutputProvenance => SynergyOutputProvenance.FinalOutput;

        /// <summary>Same arbitration re-run with authority 0; a genuine counterfactual computation, not a copy of <see cref="UserOnly"/>.</summary>
        public float[] CounterfactualNoAssistance { get; }

        /// <summary>Authority weight used for this decode; 0..1.</summary>
        public float Authority { get; }
        public bool IsSyntheticBasis { get; }

        /// <summary>Per-channel bound violations found on <see cref="FinalOutput"/> ("index:label=value outside [low, high]"); empty when clean.</summary>
        public IReadOnlyList<string> BoundViolations { get; }

        internal HandSynergyDecodeResult(float[] intent, float[] userOnly, float[] assistanceCommand,
                                         float[] finalOutput, float[] counterfactual, float authority,
                                         string[] boundViolations, bool isSyntheticBasis)
        {
            Intent = intent;
            UserOnly = userOnly;
            AssistanceCommand = assistanceCommand;
            FinalOutput = finalOutput;
            CounterfactualNoAssistance = counterfactual;
            Authority = authority;
            IsSyntheticBasis = isSyntheticBasis;
            BoundViolations = boundViolations ?? Array.Empty<string>();
        }

        /// <summary>Per-channel difference the assistance made: final - counterfactual, length 20.</summary>
        public float[] AssistEffect()
        {
            var effect = new float[FinalOutput.Length];
            for (int i = 0; i < effect.Length; i++)
                effect[i] = FinalOutput[i] - CounterfactualNoAssistance[i];
            return effect;
        }
    }
}
