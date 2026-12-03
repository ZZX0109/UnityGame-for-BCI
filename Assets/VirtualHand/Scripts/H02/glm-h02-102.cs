using System;
using UnityEngine;

namespace Neuralife.VirtualHand.H02
{
    /// <summary>
    /// GLM-H02-102: independent PIP flexion drive for the four fingers
    /// (index, middle, ring, little) on the frozen 20-control contract
    /// (HandJointLab.ControlLabels).
    ///
    /// Contract mapping (index = (finger+1)*4 offsets):
    ///   PIP flexion  = 5 + f   (5, 9, 13, 17)
    ///
    /// Independence: a PIP write never perturbs the same finger's MCP
    /// flexion, spread or DIP channels (and vice versa). The thumb channels
    /// (0,1,2,3) and the four spread channels are OUT OF SCOPE and are
    /// preserved verbatim. Provenance/authority separation: this class
    /// consumes and produces plain floats on the accepted 20-control layout;
    /// it never relabels provenance.
    /// </summary>
    public sealed class GLMH02102Runtime
    {
        /// <summary>The four in-scope fingers (0=Index .. 3=Little) on the 20-control layout.</summary>
        public static readonly int[] Fingers = { 0, 1, 2, 3 };

        /// <summary>Channel count of the frozen contract.</summary>
        public const int ControlChannelCount = 20;

        readonly float[] _channels = new float[ControlChannelCount];

        /// <summary>
        /// The frozen 20-control channel array (a DEFENSIVE COPY on every
        /// access — callers cannot bypass the independence invariant by
        /// holding the internal array).
        /// </summary>
        public float[] Snapshot()
        {
            return (float[])_channels.Clone();
        }

        /// <summary>
        /// Sets one finger's PIP flexion (0..1, 0 = straight) WITHOUT
        /// touching that finger's MCP/DIP/spread channels. The value is
        /// clamped to 0..1 — the underlying control contract is normalized.
        /// </summary>
        public void SetPipFlexion(int finger, float value)
        {
            _channels[PipFlexionChannel(finger)] = Clamp01(value);
        }

        /// <summary>Reads one finger's PIP flexion.</summary>
        public float GetPipFlexion(int finger)
        {
            return _channels[PipFlexionChannel(finger)];
        }

        /// <summary>
        /// Applies a full four-finger PIP-flexion array (index/middle/ring/
        /// little in order) atomically.
        /// </summary>
        public void SetAllPipFlexion(float[] flexions)
        {
            if (flexions == null || flexions.Length != 4)
                throw new ArgumentException("exactly four values are required (index/middle/ring/little)", nameof(flexions));
            for (int f = 0; f < 4; f++)
            {
                _channels[PipFlexionChannel(f)] = Clamp01(flexions[f]);
            }
        }

        /// <summary>
        /// Feeds a full 20-control frame (e.g. from HandMotionFrame.leftJoints
        /// / rightJoints) and returns the projected 20-control output where
        /// ONLY the four PIP-flexion channels carry this adapter's state;
        /// every other channel passes through verbatim. Throws on a
        /// non-conforming input (never silently truncates).
        /// </summary>
        public float[] Project(float[] frame20)
        {
            if (frame20 == null || frame20.Length != ControlChannelCount)
                throw new ArgumentException($"the frame must hold exactly {ControlChannelCount} channels", nameof(frame20));
            var output = (float[])frame20.Clone();
            foreach (int f in Fingers)
            {
                output[PipFlexionChannel(f)] = _channels[PipFlexionChannel(f)];
            }
            return output;
        }

        /// <summary>PIP-flexion channel of a finger (5 + f on the frozen layout).</summary>
        public static int PipFlexionChannel(int finger)
        {
            if (finger < 0 || finger > 3)
                throw new ArgumentOutOfRangeException(nameof(finger), "only fingers 0..3 (index..little) are in scope");
            return 5 + finger * 4;
        }

        static float Clamp01(float v)
        {
            if (float.IsNaN(v)) return 0f;
            return Mathf.Clamp01(v);
        }
    }
}
