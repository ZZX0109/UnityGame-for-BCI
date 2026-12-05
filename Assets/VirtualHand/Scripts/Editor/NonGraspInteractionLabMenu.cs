// GLM-H08-113: menu shim — the build logic lives in the Runtime
// assembly (NonGraspInteractionLabBuilder) so PlayMode tests exercise
// the exact scene path too.
#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;

namespace Neuralife.VirtualHand.EditorTools
{
    public static class NonGraspInteractionLabMenu
    {
        [MenuItem("Neuralife/VirtualHand/Build NonGrasp Interaction Lab")]
        public static void BuildFromMenu() =>
            Neuralife.VirtualHand.Interaction.NonGrasp
                .NonGraspInteractionLabBuilder.Build();
    }
}
#endif
