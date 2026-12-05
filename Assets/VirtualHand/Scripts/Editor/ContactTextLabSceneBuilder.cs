// GLM-H12-022 r2: menu shim — the build logic lives in the Runtime
// assembly (DexterousInputLabBridge.BuildLabScene) so PlayMode tests can
// exercise the exact scene path too.
#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;

namespace Neuralife.VirtualHand.Experiments.DexterousInputLab
{
    public static class ContactTextLabSceneBuilder
    {
        [MenuItem("Neuralife/Keyboard/Build Contact Text Lab Scene")]
        public static void BuildFromMenu() => DexterousInputLabBridge.BuildLabScene();
    }
}
#endif
