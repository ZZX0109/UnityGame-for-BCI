using System;
using UnityEngine;

namespace Neuralife.VirtualHand.H02
{
    /// <summary>
    /// GLM-H02-101: independent MCP flexion AND abduction/adduction (spread)
    /// drive for the four fingers (index, middle, ring, little) on the frozen
    /// 20-control contract (HandJointLab.ControlLabels).
    ///
    /// Contract mapping (index = (finger+1)*4 offsets):
    ///   MCP flexion  = 4 + f   (4, 8, 12, 16)
    ///   Spread       = 7 + f   (7, 11, 15, 19)
    ///
    /// Independence: writing an MCP-flexion channel never perturbs the
    /// corresponding Spread channel (and vice versa) — the r1 defect class
    /// this task forbids. The thumb channels (0,1,2,3) are OUT OF SCOPE and
    /// are preserved verbatim. Provenance/authority separation: this class
    /// consumes and produces plain floats on the accepted 20-control layout;
    /// it never relabels provenance.
    /// </summary>
    public sealed class GLMH02101Runtime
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
        /// Sets one finger's MCP flexion (0..1, 0 = straight) WITHOUT
        /// touching that finger's spread channel. The value is clamped to
        /// 0..1 — the underlying control contract is normalized.
        /// </summary>
        public void SetMcpFlexion(int finger, float value)
        {
            int channel = McpFlexionChannel(finger);
            _channels[channel] = Clamp01(value);
        }

        /// <summary>
        /// Sets one finger's abduction/adduction (spread) (0..1, 0.5 =
        /// neutral) WITHOUT touching that finger's MCP-flexion channel.
        /// </summary>
        public void SetSpread(int finger, float value)
        {
            int channel = SpreadChannel(finger);
            _channels[channel] = Clamp01(value);
        }

        /// <summary>Reads one finger's MCP flexion.</summary>
        public float GetMcpFlexion(int finger)
        {
            return _channels[McpFlexionChannel(finger)];
        }

        /// <summary>Reads one finger's spread.</summary>
        public float GetSpread(int finger)
        {
            return _channels[SpreadChannel(finger)];
        }

        /// <summary>
        /// Applies a full four-finger MCP-flexion array (index/middle/ring/
        /// little in order) atomically; spread channels are untouched.
        /// </summary>
        public void SetAllMcpFlexion(float[] flexions)
        {
            if (flexions == null || flexions.Length != 4)
                throw new ArgumentException("exactly four values are required (index/middle/ring/little)", nameof(flexions));
            for (int f = 0; f < 4; f++)
            {
                _channels[McpFlexionChannel(f)] = Clamp01(flexions[f]);
            }
        }

        /// <summary>
        /// Applies a full four-finger spread array atomically; MCP-flexion
        /// channels are untouched.
        /// </summary>
        public void SetAllSpread(float[] spreads)
        {
            if (spreads == null || spreads.Length != 4)
                throw new ArgumentException("exactly four values are required (index/middle/ring/little)", nameof(spreads));
            for (int f = 0; f < 4; f++)
            {
                _channels[SpreadChannel(f)] = Clamp01(spreads[f]);
            }
        }

        /// <summary>
        /// Feeds a full 20-control frame (e.g. from HandMotionFrame.leftJoints
        /// / rightJoints) and returns the projected 20-control output where
        /// ONLY the four MCP-flexion and four spread channels carry this
        /// adapter's state; every other channel passes through verbatim.
        /// Throws on a non-conforming input (never silently truncates).
        /// </summary>
        public float[] Project(float[] frame20)
        {
            if (frame20 == null || frame20.Length != ControlChannelCount)
                throw new ArgumentException($"the frame must hold exactly {ControlChannelCount} channels", nameof(frame20));
            var output = (float[])frame20.Clone();
            foreach (int f in Fingers)
            {
                output[McpFlexionChannel(f)] = _channels[McpFlexionChannel(f)];
                output[SpreadChannel(f)] = _channels[SpreadChannel(f)];
            }
            return output;
        }

        /// <summary>MCP-flexion channel of a finger (4 + f on the frozen layout).</summary>
        public static int McpFlexionChannel(int finger)
        {
            if (finger < 0 || finger > 3)
                throw new ArgumentOutOfRangeException(nameof(finger), "only fingers 0..3 (index..little) are in scope");
            return 4 + finger * 4;
        }

        /// <summary>Spread channel of a finger (7 + f on the frozen layout).</summary>
        public static int SpreadChannel(int finger)
        {
            if (finger < 0 || finger > 3)
                throw new ArgumentOutOfRangeException(nameof(finger), "only fingers 0..3 (index..little) are in scope");
            return 7 + finger * 4;
        }

        static float Clamp01(float v)
        {
            if (float.IsNaN(v)) return 0f;
            return Mathf.Clamp01(v);
        }
    }
}
