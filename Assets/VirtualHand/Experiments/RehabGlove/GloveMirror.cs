// Rehab glove module r2: bilateral mirror motion. The healthy hand's
// (already personal-range normalized) bends are copied onto the other
// hand so the affected virtual hand — and, behind the same seam, a
// device-assisted real hand — follows the healthy side. The mirror
// output is an algorithm-generated target pose, so its lane is
// ESTIMATED by contract (GloveProvenance.Estimated: "mirror
// generation"). No clinical claim: this is a software synchronisation
// mechanism, not a therapy effect.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public static class GloveMirror
    {
        /// <summary>Builds the mirrored frame for targetHand from the
        /// source (healthy) frame. Bend values copy through an optional
        /// gain (ROM scaling), clamped to the valid 0..1 range.</summary>
        public static GloveFrame Mirror(GloveFrame source,
            SeatedHandSide targetHand, float gain = 1f)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (targetHand == source.Hand)
                throw new ArgumentException(
                    "mirror target must be the other hand");
            if (gain < 0f) gain = 0f;
            var mirrored = new GloveFrame
            {
                Hand = targetHand, Mirror=true, Origin=source.Origin,
                TimeS = source.TimeS, ReceivedS = source.ReceivedS, Sequence = source.Sequence,
                Unit = source.Unit, Role = "mirror", ValidMask = source.ValidMask,
                Provenance = GloveProvenance.Estimated,
                SourceId = source.SourceId + ".mirror",
            };
            for (var f = 0; f < GloveFingers.Count; f++)
                mirrored.Bend[f] = Mathf.Clamp01(source.Bend[f] * gain);
            return mirrored;
        }

        /// <summary>The hand opposite to the given one.</summary>
        public static SeatedHandSide Other(SeatedHandSide hand) =>
            hand == SeatedHandSide.Left
                ? SeatedHandSide.Right
                : SeatedHandSide.Left;
    }
}
