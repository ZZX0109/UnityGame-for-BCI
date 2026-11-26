using UnityEngine;

namespace ClawMachine
{
    /// <summary>Challenge identity through cabinet colour; no task or physics mutation.</summary>
    public sealed class ClawChallengeDisplay : MonoBehaviour
    {
        [SerializeField] private ClawGameManager game;
        [SerializeField] private Renderer[] accents;
        private MaterialPropertyBlock properties;
        private int shown = -1;
        private static readonly Color[] Palette = {
            new Color(1f, 0.78f, 0.51f), new Color(1f, 0.83f, 0.63f),
            new Color(0.96f, 0.67f, 0.34f), new Color(1f, 0.75f, 0.45f)
        };
        private void OnEnable() { shown = -1; Refresh(); }
        private void LateUpdate() { Refresh(); }
        private void Refresh()
        {
            if (!game || accents == null) return;
            int index = Mathf.Clamp(game.SelectedChallengeIndex, 0, Palette.Length - 1);
            if (index == shown) return;
            if (properties == null) properties = new MaterialPropertyBlock();
            foreach (Renderer panel in accents)
            {
                if (!panel) continue;
                panel.GetPropertyBlock(properties); properties.SetColor("_Color", Palette[index]); panel.SetPropertyBlock(properties);
            }
            shown = index;
        }
    }
}
