// Rehab glove module, part 1 of the work order: the data contract.
// A GloveFrame carries per-finger bend values for one hand plus the
// provenance lane every downstream record must keep. Four lanes only —
// real measurement, algorithm estimate, device assistance, preset
// (simulated/animated) — mirroring the accepted blackboard contract.
// No patient data, no clinical claim; simulated input stays PRESET.
using System;

namespace Neuralife.VirtualHand.RehabGlove
{
    /// <summary>Where a data value came from. Every frame, record and
    /// analysis output carries exactly one lane.</summary>
    public enum GloveProvenance
    {
        /// <summary>Real sensor measurement (a physical glove device).</summary>
        Measured = 0,
        /// <summary>Algorithm estimate (mirror generation, fusion, inference).</summary>
        Estimated = 1,
        /// <summary>Machine-assisted motion driven by the rehab device.</summary>
        Assisted = 2,
        /// <summary>Simulated or animated data — never a device claim.</summary>
        Preset = 3,
    }

    /// <summary>Finger order used across the whole module.</summary>
    public static class GloveFingers
    {
        public const int Count = 5;
        public const int Thumb = 0;
        public const int Index = 1;
        public const int Middle = 2;
        public const int Ring = 3;
        public const int Little = 4;
        public static readonly string[] Names =
        {
            "Thumb", "Index", "Middle", "Ring", "Little",
        };
    }

    /// <summary>One hand's bend snapshot: five normalized 0..1 bend
    /// values (0 = straight, 1 = fully flexed). Immutable by contract;
    /// mutation goes through Clone.</summary>
    public sealed class GloveFrame
    {
        public SeatedHandSide Hand;
        public float[] Bend = new float[GloveFingers.Count];
        public double TimeS;
        public GloveProvenance Provenance;
        public string SourceId = "unknown";

        public GloveFrame Clone()
        {
            var copy = new GloveFrame
            {
                Hand = Hand,
                TimeS = TimeS,
                Provenance = Provenance,
                SourceId = SourceId,
            };
            Array.Copy(Bend, copy.Bend, GloveFingers.Count);
            return copy;
        }

        public static GloveFrame Neutral(SeatedHandSide hand,
            double timeS, GloveProvenance provenance, string sourceId)
        {
            return new GloveFrame
            {
                Hand = hand,
                TimeS = timeS,
                Provenance = provenance,
                SourceId = sourceId,
            };
        }
    }
}
