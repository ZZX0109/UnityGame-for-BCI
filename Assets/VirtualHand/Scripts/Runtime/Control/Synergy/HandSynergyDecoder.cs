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
                if (low > high)
                    throw new ArgumentException("bound low " + low + " exceeds high " + high);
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
                output[i] = Math.Min(_bounds[i].High, Math.Max(_bounds[i].Low, values[i]));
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
            if (assistanceIntent == null)
                return new float[HandSynergyBasis.ControlCount];
            if (assistanceIntent.Length > basis.Rank)
                throw new ArgumentException("assistance intent has " + assistanceIntent.Length +
                    " entries but the basis has rank " + basis.Rank, nameof(assistanceIntent));
            for (int i = 0; i < assistanceIntent.Length; i++)
                if (!float.IsFinite(assistanceIntent[i]))
                    throw new ArgumentException("assistance intent contains a non-finite value at " +
                        i, nameof(assistanceIntent));

            var command = new float[HandSynergyBasis.ControlCount];
            for (int c = 0; c < assistanceIntent.Length; c++)
            {
                float weight = assistanceIntent[c] * basis.LatentScaleInternal(c);
                if (weight == 0f) continue;
                var component = basis.ComponentInternal(c);
                for (int i = 0; i < HandSynergyBasis.ControlCount; i++)
                    command[i] += weight * component[i];
            }
            return command;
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
                blended[i] = user[i] + weight * command[i];
            return Project(blended);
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
                BoundViolations(final));
        }

        // ------------------------------------------------- offline fitting ---
        // Research parity utility: fit a basis with the SAME deterministic
        // Jacobi eigendecomposition as the H15 Python reference so a basis
        // frozen here matches one frozen there bit-for-bit on the same data.
        // This is for editor/offline freezing only — never call per frame.

        /// <summary>
        /// Offline/editor use only: fit a synergy basis from control samples
        /// using the deterministic Jacobi PCA of the H15 reference. Runtime
        /// decoding never calls this; freeze the result with
        /// <see cref="HandSynergyBasis.ToJson"/> and load it at runtime.
        /// </summary>
        public static HandSynergyBasis Fit(float[][] samples, int? rank = null,
                                           float eigenvalueTolerance = 1e-12f, bool isSynthetic = true)
        {
            if (samples == null || samples.Length == 0)
                throw new ArgumentException("cannot fit a basis from zero samples", nameof(samples));
            var rows = new double[samples.Length][];
            for (int r = 0; r < samples.Length; r++)
            {
                float[] row = RequireVector(samples[r], HandSynergyBasis.ControlCount, "sample " + r);
                rows[r] = Array.ConvertAll(row, v => (double)v);
            }

            int n = HandSynergyBasis.ControlCount;
            var mean = new double[n];
            for (int i = 0; i < n; i++)
            {
                double sum = 0.0;
                for (int r = 0; r < rows.Length; r++) sum += rows[r][i];
                mean[i] = sum / rows.Length;
            }
            var covariance = new double[n, n];
            double divisor = Math.Max(1, rows.Length - 1);
            foreach (var row in rows)
                for (int i = 0; i < n; i++)
                {
                    double ri = row[i] - mean[i];
                    if (ri == 0.0) continue;
                    for (int j = i; j < n; j++)
                        covariance[i, j] += ri * (row[j] - mean[j]);
                }
            for (int i = 0; i < n; i++)
                for (int j = i; j < n; j++)
                {
                    covariance[i, j] /= divisor;
                    covariance[j, i] = covariance[i, j];
                }

            HandSynergyFitter.JacobiEigenSymmetric(covariance, out double[] eigenvalues, out double[][] eigenvectors);

            var keep = new List<int>();
            for (int i = 0; i < n; i++)
                if (eigenvalues[i] > eigenvalueTolerance)
                    keep.Add(i);
            if (rank.HasValue)
            {
                if (rank.Value < 0 || rank.Value > n)
                    throw new ArgumentOutOfRangeException(nameof(rank),
                        "rank " + rank.Value + " exceeds the " + n + " controls");
                if (keep.Count > rank.Value)
                    keep.RemoveRange(rank.Value, keep.Count - rank.Value);
            }

            double totalVariance = 0.0;
            foreach (double v in eigenvalues)
                if (v > 0.0) totalVariance += v;

            int kept = keep.Count;
            var components = new float[kept][];
            var latentScale = new float[kept];
            var keptValues = new float[kept];
            var ratios = new float[kept];
            for (int k = 0; k < kept; k++)
            {
                int source = keep[k];
                var component = new float[n];
                for (int i = 0; i < n; i++)
                    component[i] = (float)eigenvectors[source][i];
                components[k] = component;
                keptValues[k] = (float)eigenvalues[source];
                latentScale[k] = (float)Math.Sqrt(Math.Max(0.0, eigenvalues[source]));
                ratios[k] = totalVariance > 0.0 ? (float)(eigenvalues[source] / totalVariance) : 0f;
            }

            var meanFloat = new float[n];
            for (int i = 0; i < n; i++) meanFloat[i] = (float)mean[i];
            return new HandSynergyBasis(meanFloat, components, latentScale, keptValues, ratios,
                samples.Length, rank, isSynthetic);
        }
    }

    /// <summary>
    /// Deterministic symmetric eigendecomposition by cyclic Jacobi rotations,
    /// a direct port of the H15 reference (<c>jacobi_eigen_symmetric</c>).
    /// Standard library only; no external matrix dependency is introduced.
    /// Used exclusively by the offline fitter, never at runtime decode.
    /// </summary>
    internal static class HandSynergyFitter
    {
        public static void JacobiEigenSymmetric(double[,] matrix, out double[] eigenvalues, out double[][] eigenvectors)
        {
            int n = matrix.GetLength(0);
            if (matrix.GetLength(1) != n)
                throw new ArgumentException("matrix must be square", nameof(matrix));
            var a = (double[,])matrix.Clone();
            var v = new double[n, n];
            for (int i = 0; i < n; i++)
                v[i, i] = 1.0;

            const int maxSweeps = 100;
            const double tolerance = 1e-13;
            for (int sweep = 0; sweep < maxSweeps; sweep++)
            {
                double off = 0.0;
                for (int p = 0; p < n; p++)
                    for (int q = p + 1; q < n; q++)
                        off += a[p, q] * a[p, q];
                if (Math.Sqrt(off) <= tolerance)
                    break;

                for (int p = 0; p < n - 1; p++)
                    for (int q = p + 1; q < n; q++)
                    {
                        double apq = a[p, q];
                        if (Math.Abs(apq) <= 1e-300) continue;
                        double theta = (a[q, q] - a[p, p]) / (2.0 * apq);
                        double t = theta == 0.0
                            ? 1.0
                            : (theta > 0.0 ? 1.0 : -1.0) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1.0));
                        double c = 1.0 / Math.Sqrt(t * t + 1.0);
                        double s = t * c;

                        for (int i = 0; i < n; i++)
                        {
                            if (i == p || i == q) continue;
                            double aip = a[i, p];
                            double aiq = a[i, q];
                            a[i, p] = c * aip - s * aiq;
                            a[p, i] = a[i, p];
                            a[i, q] = s * aip + c * aiq;
                            a[q, i] = a[i, q];
                        }

                        double app = a[p, p];
                        double aqq = a[q, q];
                        a[p, p] = app - t * apq;
                        a[q, q] = aqq + t * apq;
                        a[p, q] = 0.0;
                        a[q, p] = 0.0;

                        for (int i = 0; i < n; i++)
                        {
                            double vip = v[i, p];
                            double viq = v[i, q];
                            v[i, p] = c * vip - s * viq;
                            v[i, q] = s * vip + c * viq;
                        }
                    }
            }

            // Descending eigenvalue order, ties broken by index.
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            double[] rawValues = new double[n];
            for (int i = 0; i < n; i++) rawValues[i] = a[i, i];
            Array.Sort(order, (x, y) =>
            {
                int cmp = rawValues[y].CompareTo(rawValues[x]);
                return cmp != 0 ? cmp : x.CompareTo(y);
            });

            eigenvalues = new double[n];
            eigenvectors = new double[n][];
            for (int k = 0; k < n; k++)
            {
                int source = order[k];
                eigenvalues[k] = rawValues[source];
                var component = new double[n];
                for (int i = 0; i < n; i++)
                    component[i] = v[i, source];
                // Pin the sign: the largest-magnitude entry is made positive,
                // ties resolved to the lowest index (matches the reference).
                int pivot = 0;
                for (int i = 1; i < n; i++)
                    if (Math.Abs(component[i]) > Math.Abs(component[pivot]))
                        pivot = i;
                if (component[pivot] < 0.0)
                    for (int i = 0; i < n; i++)
                        component[i] = -component[i];
                double norm = 0.0;
                foreach (double value in component)
                    norm += value * value;
                norm = Math.Sqrt(norm);
                if (norm > 0.0)
                    for (int i = 0; i < n; i++)
                        component[i] /= norm;
                eigenvectors[k] = component;
            }
        }
    }
}
