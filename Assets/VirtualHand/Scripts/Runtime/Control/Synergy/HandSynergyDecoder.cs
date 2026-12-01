using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Control.Synergy
{
    /// <summary>
    /// Deterministic low-dimensional intent -> 20-control decoder with
    /// explicit shared-control arbitration, the C# runtime counterpart of the
    /// frozen H15 Python reference (BCI-Game research/virtual_hand/
    /// synergy_decoder.py). No PCA training or eigendecomposition happens at
    /// runtime: the decoder only consumes a frozen <see cref="HandSynergyBasis"/>.
    ///
    /// Arbitration (identical to the reference):
    ///   final          = clamp(user_only + authority * assistance_command)
    ///   counterfactual = clamp(user_only + 0     * assistance_command)
    ///
    /// With zero assistance the command is exactly +0.0 on every channel and
    /// clamp is idempotent on in-bounds input, so <c>FinalOutput</c> is
    /// bit-identical to <c>UserOnly</c> — required by the H15 counterfactual
    /// contract, not merely "close".
    ///
    /// Channel order is the frozen Unity 20-control contract
    /// (Thumb CMC/MCP/IP/opposition, then per finger MCP/PIP/DIP/spread),
    /// identical to the H05 <c>UNITY_CONTROL_TO_JOINT_AXIS</c> order, so a
    /// decoded vector can be handed to <c>HandRigDriver.SetControls</c>
    /// without reordering.
    /// </summary>
    public sealed class HandSynergyDecoder
    {
        /// <summary>Frozen authority range: 0 = user fully in control, 1 = assistance applied at commanded magnitude. Outside values are rejected, not clamped.</summary>
        public const float AuthorityMin = 0f;
        public const float AuthorityMax = 1f;

        /// <summary>Per-control semantic order, index 0..19.</summary>
        public static readonly string[] ControlNames =
        {
            "Thumb.CMC.flexion", "Thumb.MCP.flexion", "Thumb.IP.flexion", "Thumb.opposition",
            "Index.MCP.flexion", "Index.PIP.flexion", "Index.DIP.flexion", "Index.spread",
            "Middle.MCP.flexion", "Middle.PIP.flexion", "Middle.DIP.flexion", "Middle.spread",
            "Ring.MCP.flexion", "Ring.PIP.flexion", "Ring.DIP.flexion", "Ring.spread",
            "Little.MCP.flexion", "Little.PIP.flexion", "Little.DIP.flexion", "Little.spread",
        };

        /// <summary>Frozen per-control output bounds; defaults to [0,1] on every channel.</summary>
        public readonly struct ControlBound
        {
            public readonly float Low;
            public readonly float High;
            public ControlBound(float low, float high)
            {
                if (!float.IsFinite(low) || !float.IsFinite(high))
                    throw new ArgumentException("bounds must be finite");
                if (low < 0f || high > 1f || low > high)
                    throw new ArgumentException("bounds must satisfy 0 <= low <= high <= 1");
                Low = low;
                High = high;
            }
        }

        readonly ControlBound[] _bounds;
        readonly float _defaultAuthority;

        /// <summary>The frozen basis; set via the constructor or <see cref="SetBasis"/> before decoding.</summary>
        public HandSynergyBasis Basis { get; private set; }

        public HandSynergyDecoder(HandSynergyBasis basis = null, ControlBound[] bounds = null,
                                  float authority = AuthorityMax)
        {
            _bounds = bounds != null ? RequireBounds(bounds) : DefaultBounds();
            _defaultAuthority = RequireAuthority(authority);
            Basis = basis;
        }

        static ControlBound[] DefaultBounds()
        {
            var bounds = new ControlBound[HandSynergyBasis.ControlCount];
            for (int i = 0; i < bounds.Length; i++)
                bounds[i] = new ControlBound(0f, 1f);
            return bounds;
        }

        static ControlBound[] RequireBounds(ControlBound[] bounds)
        {
            if (bounds.Length != HandSynergyBasis.ControlCount)
                throw new ArgumentException("bounds must have " + HandSynergyBasis.ControlCount +
                    " entries; got " + bounds.Length, nameof(bounds));
            return (ControlBound[])bounds.Clone();
        }

        static float RequireAuthority(float authority)
        {
            if (!float.IsFinite(authority))
                throw new ArgumentException("authority must be finite; got " + authority, nameof(authority));
            if (authority < AuthorityMin || authority > AuthorityMax)
                throw new ArgumentOutOfRangeException(nameof(authority), authority,
                    "authority " + authority + " is outside the frozen range [" +
                    AuthorityMin + ", " + AuthorityMax + "]");
            return authority;
        }

        static float[] RequireVector(float[] values, int size, string what)
        {
            if (values == null)
                throw new ArgumentNullException(what);
            if (values.Length != size)
                throw new ArgumentException(what + " must have " + size + " entries; got " +
                    values.Length, what);
            for (int i = 0; i < values.Length; i++)
                if (!float.IsFinite(values[i]))
                    throw new ArgumentException(what + " contains a non-finite value at " +
                        i + ": " + values[i], what);
            return values;
        }

        /// <summary>Install or replace the frozen basis.</summary>
        public void SetBasis(HandSynergyBasis basis)
        {
            Basis = basis ?? throw new ArgumentNullException(nameof(basis));
        }

        HandSynergyBasis RequireBasis()
        {
            if (Basis == null)
                throw new InvalidOperationException(
                    "a frozen synergy basis must be provided (constructor or SetBasis) before decoding");
            return Basis;
        }

        /// <summary>Clamp a 20-vector into the configured bounds.</summary>
        public float[] Project(float[] controls)
        {
            float[] values = RequireVector(controls, HandSynergyBasis.ControlCount, "controls");
            var output = new float[values.Length];
            for (int i = 0; i < values.Length; i++)
                output[i] = ProjectChannel(values[i], _bounds[i]);
            return output;
        }

        /// <summary>Names of channels outside their bounds as "index:label=value outside [low, high]"; a wrong-length vector is an error, not a partial check.</summary>
        public string[] BoundViolations(float[] controls)
        {
            float[] values = RequireVector(controls, HandSynergyBasis.ControlCount, "controls");
            var problems = new List<string>();
            const float tolerance = 1e-12f;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] < _bounds[i].Low - tolerance || values[i] > _bounds[i].High + tolerance)
                    problems.Add(i + ":" + ControlNames[i] + "=" + values[i].ToString("R") +
                                 " outside [" + _bounds[i].Low + ", " + _bounds[i].High + "]");
            }
            return problems.ToArray();
        }

        /// <summary>
        /// Map an assistance latent intent onto the 20 controls through the
        /// frozen basis. A latent shorter than the rank is zero-padded; longer
        /// is rejected. Returns exactly +0.0 on every channel for null input,
        /// which is what makes the zero-assistance path bit-exact.
        /// </summary>
        public float[] AssistanceCommand(float[] assistanceIntent)
        {
            var basis = RequireBasis();
            return assistanceIntent == null
                ? new float[HandSynergyBasis.ControlCount]
                : basis.Expand(assistanceIntent, false);
        }

        static float ProjectChannel(double value, ControlBound bound)
        {
            if (value < bound.Low) return bound.Low;
            if (value > bound.High) return bound.High;
            return (float)value;
        }

        /// <summary>
        /// Shared-control arbitration: additive blend, then bounded projection.
        /// With authority 0 the result is clamp(user_only); because a zero
        /// assistance command is exactly +0.0 and clamp is idempotent on
        /// in-bounds input, the result equals user_only bit-for-bit.
        /// </summary>
        public float[] Arbitrate(float[] userOnly, float[] assistanceCommand, float? authority = null)
        {
            float[] user = RequireVector(userOnly, HandSynergyBasis.ControlCount, "user_only");
            float[] command = RequireVector(assistanceCommand, HandSynergyBasis.ControlCount, "assistance_command");
            float weight = authority.HasValue ? RequireAuthority(authority.Value) : _defaultAuthority;

            var blended = new float[HandSynergyBasis.ControlCount];
            for (int i = 0; i < blended.Length; i++)
            {
                double value = weight == 0f || command[i] == 0f
                    ? user[i] : user[i] + (double)weight * command[i];
                blended[i] = ProjectChannel(value, _bounds[i]);
            }
            return blended;
        }

        /// <summary>
        /// Decode a low-dimensional user intent, optionally with assistance.
        /// </summary>
        /// <param name="intent">Latent user intent; at most basis.Rank entries (shorter is zero-padded).</param>
        /// <param name="assistance">Latent assistance intent on the same basis; null or all-zero means no assistance, and then FinalOutput is exactly UserOnly.</param>
        /// <param name="authority">Overrides the instance default for this call; must be within [0, 1].</param>
        public HandSynergyDecodeResult Decode(float[] intent, float[] assistance = null, float? authority = null)
        {
            var basis = RequireBasis();
            float weight = authority.HasValue ? RequireAuthority(authority.Value) : _defaultAuthority;

            if (intent == null)
                throw new ArgumentNullException(nameof(intent));
            for (int i = 0; i < intent.Length; i++)
                if (!float.IsFinite(intent[i]))
                    throw new ArgumentException("intent contains a non-finite value at " +
                        i + ": " + intent[i], nameof(intent));

            float[] userOnly = Project(basis.Decode(intent));
            float[] command = AssistanceCommand(assistance);
            float[] final = Arbitrate(userOnly, command, weight);
            // The counterfactual re-runs the SAME arbitration at authority 0:
            // a real counterfactual computation, not an alias of user_only.
            float[] counterfactual = Arbitrate(userOnly, command, AuthorityMin);

            return new HandSynergyDecodeResult(
                (float[])intent.Clone(), userOnly, command, final, counterfactual, weight,
                BoundViolations(final), basis.IsSynthetic);
        }

    }
}
