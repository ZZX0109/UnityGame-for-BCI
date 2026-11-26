using UnityEngine;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// Deterministic classification of avatar renderers for the Blue transparent
    /// silhouette: the wearer's body skin (and the nested Elena hands) render with
    /// the blue outline material, while garments, shoes and hair are switched off
    /// without ever touching their material arrays.
    ///
    /// Classification reads the ORIGINAL sharedMaterial names only (case-insensitive):
    /// a renderer is hidden when any of its materials matches a garment/hair token,
    /// or when none of its materials carries a skin token. The known avatar thus
    /// classifies Body/Head-skin/Elena hands to the silhouette and Clothing, Shoes,
    /// the blunt-bob hair and the eyebrows off. Confined to the actual avatar: the
    /// controller only ever passes renderers from its own hierarchy.
    /// </summary>
    public static class BlueBodyClassifier
    {
        public enum Decision
        {
            BlueSilhouette = 0,
            Hide = 1
        }

        static readonly string[] GarmentTokens =
        {
            "cloth", "sweater", "pants", "shoe", "hair", "bob", "eyebrow",
            "toigo", "cargo", "jacket", "denim", "fabric", "shirt"
        };

        static readonly string[] SkinTokens =
        {
            "body", "nipple", "lips", "ears", "hand", "elena",
            "skin", "face", "headskin"
        };

        /// <summary>True when any material name matches a garment/hair token.</summary>
        public static bool IsGarmentOrHair(string materialName)
        {
            return MatchesAny(materialName, GarmentTokens);
        }

        /// <summary>True when the material name carries a skin token.</summary>
        public static bool IsSkinMaterial(string materialName)
        {
            return MatchesAny(materialName, SkinTokens);
        }

        /// <summary>
        /// Blue silhouette keeps only skin-classed renderers; everything else
        /// (garments, hair, unknown materials with no skin token) is hidden.
        /// </summary>
        public static Decision Classify(Renderer renderer)
        {
            if (renderer == null)
                return Decision.Hide;

            Material[] materials = renderer.sharedMaterials;
            bool anyMaterial = false;
            if (materials != null)
            {
                foreach (Material material in materials)
                {
                    if (!material)
                        continue;
                    anyMaterial = true;
                    if (IsGarmentOrHair(material.name))
                        return Decision.Hide;
                }
            }

            if (!anyMaterial)
                return Decision.Hide;   // nothing renderable to silhouette

            foreach (Material material in materials)
            {
                if (material && IsSkinMaterial(material.name))
                    return Decision.BlueSilhouette;
            }
            return Decision.Hide;   // unknown materials are not part of the skin silhouette
        }

        static bool MatchesAny(string name, string[] tokens)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            foreach (string token in tokens)
                if (name.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }
    }
}
