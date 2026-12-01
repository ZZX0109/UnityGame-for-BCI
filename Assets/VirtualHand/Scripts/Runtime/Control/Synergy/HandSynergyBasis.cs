using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Control.Synergy
{
    /// <summary>
    /// A frozen PCA synergy basis for the 20 normalized rig controls: a mean
    /// vector plus orthonormal components with per-component latent scales.
    ///
    /// Why this type exists: the H15 research decoder (BCI-Game
    /// research/virtual_hand/synergy_decoder.py) fits and applies such a basis,
    /// but the Unity runtime must consume a FROZEN basis and never run an
    /// eigendecomposition per frame. No existing production type carries this
    /// data, so this one is added; HandRigDriver and friends stay untouched.
    ///
    /// Maths (identical to the H15 reference):
    ///   latent_i = (basis_i . (x - mean)) / sqrt(lambda_i)
    ///   x_hat    = mean + sum_i latent_i * sqrt(lambda_i) * basis_i
    ///
    /// The basis is data only. A basis fitted from synthetic samples is
    /// synthetic and is never labelled as a real-user measurement; consumers
    /// must keep that provenance distinction (see <see cref="IsSynthetic"/>).
    /// </summary>
    public sealed class HandSynergyBasis
    {
        /// <summary>Number of rig control channels; fixed by the frozen contract.</summary>
        public const int ControlCount = 20;

        readonly float[] _mean;
        readonly float[][] _components;
        readonly float[] _latentScale;
        readonly float[] _eigenvalues;
        readonly float[] _explainedVarianceRatio;

        /// <summary>Mean control vector, length <see cref="ControlCount"/>.</summary>
        public float[] Mean => (float[])_mean.Clone();

        /// <summary>Rank of this basis (number of carried components).</summary>
        public int Rank => _components.Length;

        /// <summary>True when the basis was fitted from synthetic samples (never real-user data).</summary>
        public bool IsSynthetic { get; }

        /// <summary>Sample count used when fitting; -1 when the basis was provided without fit metadata.</summary>
        public int SampleCount { get; }

        /// <summary>Rank requested at fit time, or null when no rank was requested.</summary>
        public int? RequestedRank { get; }

        /// <summary>Per-component eigenvalue, length <see cref="Rank"/>.</summary>
        public float[] Eigenvalues => (float[])_eigenvalues.Clone();

        /// <summary>Per-component latent scale (sqrt of the eigenvalue), length <see cref="Rank"/>.</summary>
        public float[] LatentScale => (float[])_latentScale.Clone();

        /// <summary>Per-component share of total variance, length <see cref="Rank"/>.</summary>
        public float[] ExplainedVarianceRatio => (float[])_explainedVarianceRatio.Clone();

        /// <summary>Component row without cloning; for internal hot-path use by the decoder.</summary>
        internal float[] ComponentInternal(int index) => _components[index];

        /// <summary>Latent scale entry without cloning; for internal hot-path use by the decoder.</summary>
        internal float LatentScaleInternal(int index) => _latentScale[index];

        /// <summary>Number of components with a non-negligible eigenvalue (&gt; 1e-12 at fit time).</summary>
        public int DataRank
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _eigenvalues.Length; i++)
                    if (_eigenvalues[i] > 1e-12f) count++;
                return count;
            }
        }

        /// <summary>
        /// Build a basis from explicit frozen data. Use this at integration
        /// time after freezing a research-side basis to JSON
        /// (<see cref="ToJson"/>) or load one with <see cref="LoadJson"/>.
        /// </summary>
        public HandSynergyBasis(float[] mean, float[][] components, float[] latentScale,
                                float[] eigenvalues, float[] explainedVarianceRatio,
                                int sampleCount, int? requestedRank, bool isSynthetic)
        {
            _mean = RequireVector(mean, ControlCount, "mean");
            if (components == null || components.Length == 0)
                throw new ArgumentException("basis needs at least one component", nameof(components));
            int rank = components.Length;
            _components = new float[rank][];
            for (int i = 0; i < rank; i++)
                _components[i] = RequireVector(components[i], ControlCount, "component " + i);
            _latentScale = RequireVector(latentScale, rank, "latentScale");
            _eigenvalues = eigenvalues != null ? RequireVector(eigenvalues, rank, "eigenvalues") : new float[rank];
            _explainedVarianceRatio = explainedVarianceRatio != null
                ? RequireVector(explainedVarianceRatio, rank, "explainedVarianceRatio")
                : new float[rank];
            SampleCount = sampleCount;
            RequestedRank = requestedRank;
            IsSynthetic = isSynthetic;
        }

        static float[] RequireVector(float[] values, int size, string what)
        {
            if (values == null || values.Length != size)
                throw new ArgumentException(what + " must have " + size + " entries; got " +
                    (values == null ? "null" : values.Length.ToString()), nameof(values));
            for (int i = 0; i < values.Length; i++)
                if (!float.IsFinite(values[i]))
                    throw new ArgumentException(what + " contains a non-finite value at " + i, nameof(values));
            return (float[])values.Clone();
        }

        /// <summary>
        /// Project 20 controls onto the latent intent. Input must be finite,
        /// exactly <see cref="ControlCount"/> entries.
        /// </summary>
        public float[] Encode(float[] controls)
        {
            float[] x = RequireVector(controls, ControlCount, "controls");
            var latent = new float[Rank];
            for (int c = 0; c < Rank; c++)
            {
                float projection = 0f;
                var component = _components[c];
                for (int i = 0; i < ControlCount; i++)
                    projection += component[i] * (x[i] - _mean[i]);
                latent[c] = _latentScale[c] <= 0f ? 0f : projection / _latentScale[c];
            }
            return latent;
        }

        /// <summary>
        /// Reconstruct 20 controls from a latent intent. A latent shorter than
        /// the rank is zero-padded; a longer one is rejected, because silently
        /// ignoring extra intent would hide a caller error.
        /// </summary>
        public float[] Decode(float[] latent)
        {
            if (latent == null)
                throw new ArgumentNullException(nameof(latent));
            if (latent.Length > Rank)
                throw new ArgumentException("intent has " + latent.Length + " entries but the basis has rank " +
                    Rank + "; extra intent is rejected, not truncated", nameof(latent));
            for (int i = 0; i < latent.Length; i++)
                if (!float.IsFinite(latent[i]))
                    throw new ArgumentException("intent contains a non-finite value at " + i, nameof(latent));

            var output = (float[])_mean.Clone();
            for (int c = 0; c < latent.Length; c++)
            {
                float weight = latent[c] * _latentScale[c];
                if (weight == 0f) continue;
                var component = _components[c];
                for (int i = 0; i < ControlCount; i++)
                    output[i] += weight * component[i];
            }
            return output;
        }

        // ------------------------------------------------ serialization ---
        // Frozen basis transport format. Kept explicit (no external JSON
        // dependency): JsonUtility handles serializable DTOs with plain
        // arrays, which is all a frozen basis needs.

        [Serializable]
        class BasisComponentDto
        {
            public float[] values;
        }

        [Serializable]
        class BasisDto
        {
            public string format = "neuralife.hand-synergy-basis/v1";
            public float[] mean;
            public BasisComponentDto[] components;
            public float[] latentScale;
            public float[] eigenvalues;
            public float[] explainedVarianceRatio;
            public int sampleCount = -1;
            public int requestedRank = -1;   // -1 = no rank requested
            public bool isSynthetic = true;  // default honest provenance
        }

        /// <summary>Serialize this basis to the frozen JSON transport format.</summary>
        public string ToJson()
        {
            var dto = new BasisDto
            {
                mean = (float[])_mean.Clone(),
                components = new BasisComponentDto[Rank],
                latentScale = (float[])_latentScale.Clone(),
                eigenvalues = (float[])_eigenvalues.Clone(),
                explainedVarianceRatio = (float[])_explainedVarianceRatio.Clone(),
                sampleCount = SampleCount,
                requestedRank = RequestedRank ?? -1,
                isSynthetic = IsSynthetic,
            };
            for (int i = 0; i < Rank; i++)
                dto.components[i] = new BasisComponentDto { values = (float[])_components[i].Clone() };
            return JsonUtility.ToJson(dto);
        }

        /// <summary>Load a frozen basis from JSON (e.g. a TextAsset in a Resources folder).</summary>
        public static HandSynergyBasis LoadJson(string json)
        {
            if (string.IsNullOrEmpty(json))
                throw new ArgumentException("basis JSON is empty", nameof(json));
            BasisDto dto;
            try
            {
                dto = JsonUtility.FromJson<BasisDto>(json);
            }
            catch (Exception ex)
            {
                throw new ArgumentException("basis JSON failed to parse: " + ex.Message, nameof(json));
            }
            if (dto == null || dto.components == null || dto.components.Length == 0)
                throw new ArgumentException("basis JSON has no components", nameof(json));
            var components = new float[dto.components.Length][];
            for (int i = 0; i < dto.components.Length; i++)
                components[i] = dto.components[i]?.values;
            return new HandSynergyBasis(
                dto.mean, components, dto.latentScale,
                dto.eigenvalues, dto.explainedVarianceRatio,
                dto.sampleCount, dto.requestedRank >= 0 ? (int?)dto.requestedRank : null,
                dto.isSynthetic);
        }

        /// <summary>Load a frozen basis from a TextAsset.</summary>
        public static HandSynergyBasis Load(TextAsset asset)
        {
            if (asset == null)
                throw new ArgumentNullException(nameof(asset));
            return LoadJson(asset.text);
        }
    }
}
