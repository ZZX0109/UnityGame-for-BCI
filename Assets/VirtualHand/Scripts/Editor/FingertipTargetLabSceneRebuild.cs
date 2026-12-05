// GLM-H05-104 r12: batch entry to rebuild the saved lab scene with the
// solver-frame handles + visible drag bodies (executeMethod needs a
// parameterless static method).
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.EditorTools
{
    public static class FingertipTargetLabSceneRebuild
    {
        public static void Rebuild()
        {
            FingertipTargetLabBuilder.Build();
            AssetDatabase.SaveAssets();
            Debug.Log("[H05-104-r12] lab scene rebuilt at " +
                      FingertipTargetLabBuilder.ScenePath);
        }
    }
}
