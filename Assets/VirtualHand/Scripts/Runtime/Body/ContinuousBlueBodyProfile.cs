using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// Build metadata for the Blue-only continuous body mesh
    /// (<c>Assets/StreetCrossing/Resources/ContinuousBlueBody.asset</c>).
    ///
    /// The mesh itself is the runtime payload; everything else on this asset exists so
    /// <see cref="ContinuousBlueBody"/> can refuse an incompatible mesh instead of
    /// rendering a torn arm, and so a QA run can quote what the builder actually did
    /// (restored triangle count, bones, head-exclusion proof) without re-running the build.
    ///
    /// Produced by <c>Neuralife.VirtualHand.Editor.ContinuousBlueBodyBuilder.Build</c>.
    /// Never hand-edited: re-running the builder overwrites every field in place so the
    /// asset keeps its GUID (idempotent build).
    /// </summary>
    [CreateAssetMenu(menuName = "Neuralife/Virtual Hand/Body/Continuous Blue Body Profile",
                     fileName = "ContinuousBlueBodyProfile")]
    public sealed class ContinuousBlueBodyProfile : ScriptableObject
    {
        /// <summary>Bumped whenever the builder's output contract changes.</summary>
        public const string CurrentBuilderVersion = "continuous-blue-body-1";

        /// <summary>Material-name prefix stripped before source/current slot names are compared.</summary>
        public const string AvatarMaterialPrefix = "Avatar_";

        [Header("Mesh (the only runtime payload)")]
        [Tooltip("Body skin mesh with the FBX hand triangles restored and the head split preserved.")]
        public Mesh mesh;

        [Header("Provenance")]
        public string builderVersion = CurrentBuilderVersion;
        public string builtUtc;
        public string sourceFbxPath;
        public string sourceFbxGuid;
        public string sourceMeshName;
        public string sourceBodyMeshName;
        public string sourceBodyMeshGuid;

        [Header("Compatibility contract (validated against the live Body renderer)")]
        [Tooltip("Vertex count shared with the source FBX mesh and the delivered Body mesh.")]
        public int vertexCount;
        public int bindposeCount;
        [Tooltip("Order-sensitive hash of the bindposes: proves the bone set AND order match.")]
        public string bindposeHash;
        [Tooltip("Body-skeleton bone names in bind order (53 for the neutral adult avatar).")]
        public string[] boneNames = Array.Empty<string>();
        [Tooltip("True when the live Body renderer's bone names were compared one by one at build time.")]
        public bool boneOrderValidatedByName;

        [Header("Material slot mapping (index-aligned with the mesh submeshes)")]
        [Tooltip("Material slots the delivered Body renderer owns = the submeshes that carry triangles.")]
        public int materialSlotCount;
        public string[] materialNames = Array.Empty<string>();
        public string[] sourceMaterialNames = Array.Empty<string>();
        [Tooltip("Trailing empty submeshes kept so the Blue mesh mirrors the source FBX material-slot layout.")]
        public int emptyPaddingSubmeshCount;

        [Header("Build report")]
        public int[] restoredTrianglesPerSlot = Array.Empty<int>();
        [Tooltip("Hand triangles added back into the Blue body mesh.")]
        public int restoredTriangleCount;
        [Tooltip("Triangles the delivered Body mesh carried before the restoration.")]
        public int bodyTriangleCountBeforeRestore;
        [Tooltip("Head/face triangles deliberately left out of the Body mesh.")]
        public int headExcludedTriangleCount;
        public int headExcludedVertexCount;
        public int handMarkedVertexCount;
        [Tooltip("True only when the builder proved (set equality) that every added triangle is a hand triangle.")]
        public bool headExclusionProven;
        public string headExclusionProof;

        /// <summary>True when the compatibility contract is complete enough to validate a live renderer.</summary>
        public bool HasCompatibilityContract =>
            mesh != null && bindposeCount > 0 && !string.IsNullOrEmpty(bindposeHash) &&
            boneNames != null && boneNames.Length > 0;

        /// <summary>
        /// Order-sensitive, platform-stable hash of a bindpose array. Values are quantized
        /// to 1e-4 m so editor and device (float32 either way) agree, and compared through
        /// integers so no string/float formatting can drift between platforms.
        /// </summary>
        public static string HashBindposes(Matrix4x4[] bindposes)
        {
            if (bindposes == null)
                return "(null)";

            unchecked
            {
                const uint prime = 16777619u;
                uint hash = 2166136261u;
                for (int i = 0; i < bindposes.Length; i++)
                {
                    Matrix4x4 m = bindposes[i];
                    for (int column = 0; column < 4; column++)
                        for (int row = 0; row < 4; row++)
                            hash = Mix(hash, Quantize(m[row, column]), prime);
                }
                return bindposes.Length.ToString() + ":" + hash.ToString("x8");
            }
        }

        /// <summary>
        /// Strips the optional avatar material prefix and Unity's runtime "(Instance)"
        /// suffix so a source FBX slot name and a delivered slot name compare equal.
        ///
        /// Measured on the delivered assets (Assets/VirtualHand/Models/FullBody/Generated):
        /// the generated materials keep the FBX names verbatim ("Human.body",
        /// "Human.nipple", "Human.ears", "Human.lips"), so today no prefix is present and
        /// the strip is a no-op. It is kept because other avatar pipelines in this project
        /// clone materials as "Avatar_&lt;source name&gt;"; both spellings must map to the
        /// same source slot instead of silently losing a slot.
        /// </summary>
        public static string NormalizeMaterialName(string materialName)
        {
            if (string.IsNullOrEmpty(materialName))
                return string.Empty;

            string name = materialName.Trim();
            if (name.StartsWith(AvatarMaterialPrefix, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(AvatarMaterialPrefix.Length);

            int instanceSuffix = name.IndexOf(" (Instance)", StringComparison.Ordinal);
            if (instanceSuffix >= 0)
                name = name.Substring(0, instanceSuffix);

            return name.Trim();
        }

        static uint Mix(uint hash, int value, uint prime)
        {
            unchecked
            {
                for (int b = 0; b < 4; b++)
                {
                    hash ^= (byte)((uint)value >> (8 * b));
                    hash *= prime;
                }
                return hash;
            }
        }

        static int Quantize(float value)
        {
            float scaled = Mathf.Round(value * 10000f);
            // Clamp before the cast: a non-finite or absurd bindpose entry must still
            // hash deterministically instead of depending on the runtime's cast behavior.
            if (float.IsNaN(scaled)) return 0;
            if (scaled > 2000000000f) return 2000000000;
            if (scaled < -2000000000f) return -2000000000;
            return (int)scaled;
        }
    }
}
