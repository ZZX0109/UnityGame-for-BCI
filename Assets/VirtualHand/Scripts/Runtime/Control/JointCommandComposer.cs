using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand.Control
{
    /// <summary>
    /// DOF kind a control channel drives. The frozen 20-control contract keeps
    /// its indices; this enum only classifies which anatomical DOF a channel
    /// belongs to so a source cannot silently write an unsupported DOF.
    /// </summary>
    public enum JointDofKind
    {
        Flexion = 0,
        Spread = 1
    }

    /// <summary>
    /// Provenance classes a command layer may claim. They mirror the blackboard
    /// data contract: measurement, prediction, inference, assistance and the
    /// final composed output stay separate and never overwrite each other's
    /// label.
    /// </summary>
    public static class JointCommandProvenance
    {
        public const string Manual = "manual";
        public const string Replay = "replay";
        public const string Device = "device";
        public const string Measurement = "measurement";
        public const string Prediction = "prediction";
        public const string Inference = "inference";
        public const string Assistance = "assistance";

        public static bool IsKnown(string value)
        {
            return value == Manual || value == Replay || value == Device ||
                   value == Measurement || value == Prediction ||
                   value == Inference || value == Assistance;
        }
    }

    /// <summary>
    /// One sparse command source. Values are normalized 0..1 control-space
    /// commands over the frozen per-hand 20-control contract (declared
    /// normalized, not SI degrees). Mask marks the channels this layer drives;
    /// unmasked channels are ignored for this layer.
    /// </summary>
    public sealed class JointCommandLayer
    {
        public const int ChannelCount = 20;

        public string Name { get; }
        public string Provenance { get; }
        /// <summary>Higher authority wins a contested channel; ties break by name then list order.</summary>
        public int Authority { get; }
        /// <summary>True for every channel this layer drives.</summary>
        public bool[] Mask { get; }
        /// <summary>Normalized 0..1 command per channel; only masked channels are read.</summary>
        public float[] Values { get; }
        /// <summary>DOFs this layer may write; a contested write outside this set is refused.</summary>
        public IReadOnlyList<JointDofKind> SupportedDofs { get; }

        public JointCommandLayer(string name, string provenance, int authority,
                                 bool[] mask, float[] values,
                                 IReadOnlyList<JointDofKind> supportedDofs)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("layer name is required", nameof(name));
            if (!JointCommandProvenance.IsKnown(provenance))
                throw new ArgumentException("provenance must be a known class", nameof(provenance));
            if (mask == null || mask.Length != ChannelCount)
                throw new ArgumentException($"mask must hold {ChannelCount} channels", nameof(mask));
            if (values == null || values.Length != ChannelCount)
                throw new ArgumentException($"values must hold {ChannelCount} channels", nameof(values));

            Name = name;
            Provenance = provenance;
            Authority = authority;
            Mask = (bool[])mask.Clone();
            Values = (float[])values.Clone();
            SupportedDofs = supportedDofs ?? throw new ArgumentNullException(nameof(supportedDofs));
        }

        public bool Masks(int channel)
        {
            return channel >= 0 && channel < ChannelCount && Mask[channel];
        }
    }

    /// <summary>
    /// Per-channel anatomical ROM (normalized control units) and temporal
    /// bounds (normalized units per second and per second squared). Arrays are
    /// indexed by the frozen 0..19 control index; each instance owns its copy
    /// so two hands may carry different profiles without interference.
    /// </summary>
    public sealed class JointCommandLimits
    {
        public const int ChannelCount = JointCommandLayer.ChannelCount;

        public float[] RomMin { get; }
        public float[] RomMax { get; }
        public float[] MaxVelocity { get; }
        public float[] MaxAcceleration { get; }
        public JointDofKind[] ChannelDof { get; }

        public JointCommandLimits(float[] romMin, float[] romMax,
                                  float[] maxVelocity, float[] maxAcceleration,
                                  JointDofKind[] channelDof)
        {
            if (romMin == null || romMax == null || maxVelocity == null ||
                maxAcceleration == null || channelDof == null)
                throw new ArgumentNullException(nameof(romMin));
            if (romMin.Length != ChannelCount || romMax.Length != ChannelCount ||
                maxVelocity.Length != ChannelCount || maxAcceleration.Length != ChannelCount ||
                channelDof.Length != ChannelCount)
                throw new ArgumentException($"all limit arrays must hold {ChannelCount} channels");

            for (int i = 0; i < ChannelCount; i++)
            {
                if (float.IsNaN(romMin[i]) || float.IsInfinity(romMin[i]) ||
                    float.IsNaN(romMax[i]) || float.IsInfinity(romMax[i]))
                    throw new ArgumentException($"ROM bounds at channel {i} must be finite");
                if (!(romMin[i] <= romMax[i]))
                    throw new ArgumentException($"ROM min must not exceed max at channel {i}");
                if (float.IsNaN(maxVelocity[i]) || float.IsInfinity(maxVelocity[i]) || maxVelocity[i] < 0f)
                    throw new ArgumentException($"velocity bound at channel {i} must be finite and non-negative");
                if (float.IsNaN(maxAcceleration[i]) || float.IsInfinity(maxAcceleration[i]) || maxAcceleration[i] < 0f)
                    throw new ArgumentException($"acceleration bound at channel {i} must be finite and non-negative");
            }

            RomMin = (float[])romMin.Clone();
            RomMax = (float[])romMax.Clone();
            MaxVelocity = (float[])maxVelocity.Clone();
            MaxAcceleration = (float[])maxAcceleration.Clone();
            ChannelDof = (JointDofKind[])channelDof.Clone();
        }
    }

    /// <summary>Typed refusal: why a layer was rejected for one channel.</summary>
    public readonly struct JointCommandRefusal
    {
        public string Code { get; }
        public string LayerName { get; }
        public int Channel { get; }
        public string Detail { get; }

        public JointCommandRefusal(string code, string layerName, int channel, string detail)
        {
            Code = code;
            LayerName = layerName;
            Channel = channel;
            Detail = detail ?? string.Empty;
        }

        public override string ToString()
        {
            return $"{Code}:{LayerName}:ch{Channel}:{Detail}";
        }

        public static string DescribeCode(string code)
        {
            switch (code)
            {
                case Codes.NanCommand: return "layer command value is non-finite and cannot be driven";
                case Codes.UnsupportedDof: return "layer does not declare support for this channel's DOF";
                case Codes.OutOfContract: return "command value outside the declared normalized 0..1 contract";
                case Codes.DuplicateSourceKey: return "two layers share authority and name; source identity is ambiguous";
                default: return "unspecified refusal";
            }
        }

        public static class Codes
        {
            public const string NanCommand = "NAN_COMMAND";
            public const string UnsupportedDof = "UNSUPPORTED_DOF";
            public const string OutOfContract = "OUT_OF_CONTRACT";
            public const string DuplicateSourceKey = "DUPLICATE_SOURCE_KEY";
        }
    }

    /// <summary>
    /// Deterministic composition result: final controls, which layer won each
    /// channel, and every typed refusal raised while composing. The final
    /// output is its own provenance class (composed output) and never reported
    /// as measurement, prediction, inference or assistance.
    /// </summary>
    public sealed class JointCommandComposition
    {
        public float[] Controls { get; }
        /// <summary>Winning layer name per channel, or null where no layer drove it.</summary>
        public string[] Winner { get; }
        public IReadOnlyList<JointCommandRefusal> Refusals { get; }
        /// <summary>True when composition produced drivable output (possibly holding previous state).</summary>
        public bool Valid { get; }

        public JointCommandComposition(float[] controls, string[] winner,
                                       IReadOnlyList<JointCommandRefusal> refusals, bool valid)
        {
            Controls = controls;
            Winner = winner;
            Refusals = refusals;
            Valid = valid;
        }
    }

    /// <summary>
    /// Composes sparse per-joint command layers by declared authority, then
    /// projects the winner of every channel onto anatomical ROM and temporal
    /// (velocity/acceleration) bounds. All state is per instance: two hands,
    /// or two profiles, never share a cache. Composition order is total: sort
    /// by authority descending, then layer name ordinal — the caller's list
    /// order is never consulted, and layers sharing both authority and name
    /// are refused as ambiguous duplicate source keys.
    /// </summary>
    public sealed class JointCommandComposer
    {
        public const int ChannelCount = JointCommandLayer.ChannelCount;
        public const string OutputProvenance = "composed_output";

        private readonly JointCommandLimits _limits;
        private readonly float[] _position;
        private readonly float[] _velocity;
        private readonly JointCommandLayer[] _winner;
        private readonly float[] _heldTarget;

        /// <summary>Channels currently tracked by the temporal projector.</summary>
        public int TrackedChannels => ChannelCount;

        public JointCommandComposer(JointCommandLimits limits)
        {
            _limits = limits ?? throw new ArgumentNullException(nameof(limits));
            _position = new float[ChannelCount];
            _velocity = new float[ChannelCount];
            _winner = new JointCommandLayer[ChannelCount];
            _heldTarget = new float[ChannelCount];
            Reset();
        }

        /// <summary>Resets the projector to the anatomical rest pose (ROM minimum).</summary>
        public void Reset()
        {
            for (int i = 0; i < ChannelCount; i++)
            {
                _position[i] = Clamp(_limits.RomMin[i], _limits.RomMin[i], _limits.RomMax[i]);
                _velocity[i] = 0f;
                _winner[i] = null;
                _heldTarget[i] = _position[i];
            }
        }

        /// <summary>
        /// Starts a new source epoch from the pose already displayed by the
        /// production writer. This clears velocity/winner history without
        /// snapping the composer back to ROM minimum before the next command.
        /// </summary>
        public void Reset(float[] currentControls)
        {
            if (currentControls == null || currentControls.Length != ChannelCount)
                throw new ArgumentException(
                    $"currentControls must hold {ChannelCount} channels",
                    nameof(currentControls));
            for (int i = 0; i < ChannelCount; i++)
            {
                float value = currentControls[i];
                if (float.IsNaN(value) || float.IsInfinity(value))
                    throw new ArgumentException(
                        $"currentControls[{i}] must be finite",
                        nameof(currentControls));
                _position[i] = Clamp(value, _limits.RomMin[i], _limits.RomMax[i]);
                _velocity[i] = 0f;
                _winner[i] = null;
                _heldTarget[i] = _position[i];
            }
        }

        /// <summary>
        /// Composes the given layers (order-independent) and projects the
        /// result onto ROM and temporal bounds for the fixed integration step
        /// dt in seconds. Returns the typed composition decision.
        /// </summary>
        public JointCommandComposition Compose(IReadOnlyList<JointCommandLayer> layers, float dt)
        {
            if (layers == null) throw new ArgumentNullException(nameof(layers));
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
                throw new ArgumentOutOfRangeException(nameof(dt), "dt must be a positive finite time in seconds");

            var refusals = new List<JointCommandRefusal>();
            var ordered = OrderDeterministically(layers, refusals);

            var target = new float[ChannelCount];
            var winner = new JointCommandLayer[ChannelCount];
            var drove = new bool[ChannelCount];

            for (int c = 0; c < ChannelCount; c++)
            {
                target[c] = _heldTarget[c];
                winner[c] = _winner[c];
            }

            for (int li = 0; li < ordered.Count; li++)
            {
                JointCommandLayer layer = ordered[li];
                for (int c = 0; c < ChannelCount; c++)
                {
                    if (!layer.Mask[c]) continue;
                    if (drove[c]) continue;

                    string refusal = ValidateWrite(layer, c);
                    if (refusal != null)
                    {
                        refusals.Add(new JointCommandRefusal(refusal, layer.Name, c,
                            JointCommandRefusal.DescribeCode(refusal)));
                        continue;
                    }

                    target[c] = layer.Values[c];
                    winner[c] = layer;
                    drove[c] = true;
                }
            }

            float[] projected = ProjectLimits(target, dt);

            var winners = new string[ChannelCount];
            for (int c = 0; c < ChannelCount; c++)
            {
                winners[c] = winner[c] != null ? winner[c].Name : null;
                _heldTarget[c] = target[c];
                _winner[c] = winner[c];
            }

            return new JointCommandComposition(projected, winners, refusals, true);
        }

        /// <summary>
        /// Validates one layer write on one channel: non-finite commands, DOF
        /// support and the normalized 0..1 contract are enforced with typed
        /// codes. Returns a refusal code or null when acceptable.
        /// </summary>
        private string ValidateWrite(JointCommandLayer layer, int channel)
        {
            float value = layer.Values[channel];
            if (float.IsNaN(value) || float.IsInfinity(value))
                return JointCommandRefusal.Codes.NanCommand;

            if (value < 0f || value > 1f)
                return JointCommandRefusal.Codes.OutOfContract;

            JointDofKind channelDof = _limits.ChannelDof[channel];
            bool supported = false;
            for (int i = 0; i < layer.SupportedDofs.Count; i++)
            {
                if (layer.SupportedDofs[i] == channelDof) { supported = true; break; }
            }
            if (!supported)
                return JointCommandRefusal.Codes.UnsupportedDof;

            return null;
        }

        /// <summary>Position below which the projector snaps exactly onto the target.</summary>
        private const float ArrivalEpsilon = 1e-4f;

        /// <summary>
        /// Projects one composed target through ROM clamp, velocity limit and
        /// acceleration limit for the step dt (seconds), advancing the
        /// instance's temporal state. The desired velocity is capped by the
        /// closed-form braking bound sqrt((a·dt)² + 2·a·s) − a·dt, which
        /// preserves the invariant v² ≤ 2·a·s (can always brake to the target)
        /// across steps, and by the one-step-arrival bound s/dt, so a step can
        /// never cross the target. Pure with respect to anything but this
        /// instance's own state.
        /// </summary>
        public float[] ProjectLimits(float[] target, float dt)
        {
            if (target == null || target.Length != ChannelCount)
                throw new ArgumentException($"target must hold {ChannelCount} channels", nameof(target));

            float[] result = new float[ChannelCount];
            for (int c = 0; c < ChannelCount; c++)
            {
                float romMin = _limits.RomMin[c];
                float romMax = _limits.RomMax[c];
                float wanted = Clamp(target[c], romMin, romMax);
                float vmax = _limits.MaxVelocity[c];
                float amax = _limits.MaxAcceleration[c];

                float remaining = wanted - _position[c];
                float distance = Mathf.Abs(remaining);

                float output;
                if (distance <= ArrivalEpsilon)
                {
                    // Close enough to land exactly on the target this step.
                    _position[c] = wanted;
                    _velocity[c] = 0f;
                    result[c] = wanted;
                    continue;
                }

                // Braking cap for the end-of-step speed (see summary).
                float brakingCap = Mathf.Sqrt((amax * dt) * (amax * dt) + 2f * amax * distance) - amax * dt;
                float speedCap = Mathf.Min(vmax, Mathf.Min(brakingCap, distance / dt));
                float desired = Clamp(remaining / dt, -speedCap, speedCap);

                float newVelocity = MoveTowards(_velocity[c], desired, amax * dt);
                float newPos = _position[c] + newVelocity * dt;

                // Never pass the target within a step; stay inside ROM.
                if (remaining >= 0f) newPos = Mathf.Min(newPos, wanted);
                else newPos = Mathf.Max(newPos, wanted);
                newPos = Clamp(newPos, romMin, romMax);

                float actualVelocity = (newPos - _position[c]) / dt;
                _velocity[c] = Clamp(actualVelocity, -vmax, vmax);
                _position[c] = newPos;
                output = newPos;
                result[c] = output;
            }

            return result;
        }

        /// <summary>
        /// Static DOF-support audit for a layer against a channel DOF map:
        /// returns typed refusals for every masked channel whose DOF the layer
        /// does not declare. Does not mutate the layer.
        /// </summary>
        public static IReadOnlyList<JointCommandRefusal> RejectUnsupportedDofs(
            JointCommandLayer layer, JointDofKind[] channelDof)
        {
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            if (channelDof == null || channelDof.Length != ChannelCount)
                throw new ArgumentException($"channelDof must hold {ChannelCount} channels", nameof(channelDof));

            var refusals = new List<JointCommandRefusal>();
            for (int c = 0; c < ChannelCount; c++)
            {
                if (!layer.Mask[c]) continue;
                bool supported = false;
                for (int i = 0; i < layer.SupportedDofs.Count; i++)
                {
                    if (layer.SupportedDofs[i] == channelDof[c]) { supported = true; break; }
                }
                if (!supported)
                {
                    refusals.Add(new JointCommandRefusal(
                        JointCommandRefusal.Codes.UnsupportedDof, layer.Name, c,
                        JointCommandRefusal.DescribeCode(JointCommandRefusal.Codes.UnsupportedDof)));
                }
            }
            return refusals;
        }

        /// <summary>
        /// Total deterministic order: authority descending, then name ordinal.
        /// The input list order is never consulted: two layers sharing both
        /// authority and name are ambiguous source identities and are refused
        /// wholesale (typed DUPLICATE_SOURCE_KEY refusal for both keys) rather
        /// than resolved by caller order.
        /// </summary>
        private List<JointCommandLayer> OrderDeterministically(
            IReadOnlyList<JointCommandLayer> layers, List<JointCommandRefusal> refusals)
        {
            var indexed = new List<(JointCommandLayer layer, int index)>(layers.Count);
            for (int i = 0; i < layers.Count; i++)
            {
                if (layers[i] == null) throw new ArgumentException("layer list must not contain null", nameof(layers));
                indexed.Add((layers[i], i));
            }

            // Ambiguous duplicate source identities: same authority + name.
            // Rejecting them keeps the composition order-independent, because
            // caller list index is no longer consulted anywhere.
            var seen = new HashSet<(int, string)>();
            var ambiguous = new HashSet<string>();
            foreach (var (layer, _) in indexed)
            {
                var key = (layer.Authority, layer.Name);
                if (!seen.Add(key)) ambiguous.Add(layer.Name);
            }
            if (ambiguous.Count > 0)
            {
                // One typed refusal per ambiguous layer, so every duplicated
                // source identity is individually accounted for.
                for (int i = indexed.Count - 1; i >= 0; i--)
                {
                    if (!ambiguous.Contains(indexed[i].layer.Name)) continue;
                    refusals.Add(new JointCommandRefusal(
                        JointCommandRefusal.Codes.DuplicateSourceKey, indexed[i].layer.Name, -1,
                        "two or more layers share authority and name; " +
                        "give each source a unique stable identity"));
                    indexed.RemoveAt(i);
                }
            }

            indexed.Sort((a, b) =>
            {
                int byAuthority = b.layer.Authority.CompareTo(a.layer.Authority);
                if (byAuthority != 0) return byAuthority;
                return string.CompareOrdinal(a.layer.Name, b.layer.Name);
            });

            var ordered = new List<JointCommandLayer>(indexed.Count);
            for (int i = 0; i < indexed.Count; i++) ordered.Add(indexed[i].layer);
            return ordered;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static float MoveTowards(float current, float target, float maxDelta)
        {
            if (maxDelta <= 0f || float.IsNaN(maxDelta)) return current;
            float delta = target - current;
            if (delta > maxDelta) return current + maxDelta;
            if (delta < -maxDelta) return current - maxDelta;
            return target;
        }

        /// <summary>Diagnostic dump used by evidence fixtures; stable and unit-labeled.</summary>
        public string DescribeState(string unitNote)
        {
            var sb = new StringBuilder();
            sb.Append("JointCommandComposer state (normalized control units");
            sb.Append(string.IsNullOrEmpty(unitNote) ? ")" : "; " + unitNote + ")");
            sb.Append('\n');
            for (int c = 0; c < ChannelCount; c++)
            {
                sb.Append("ch").Append(c)
                  .Append(" pos=").Append(_position[c].ToString("R"))
                  .Append(" vel=").Append(_velocity[c].ToString("R"))
                  .Append(" winner=").Append(_winner[c] != null ? _winner[c].Name : "-")
                  .Append('\n');
            }
            return sb.ToString();
        }
    }
}
