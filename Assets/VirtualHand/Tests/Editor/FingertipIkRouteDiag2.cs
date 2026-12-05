// H05-102 r5 (hour19 rework): deeper diagnostic - what does the router see?
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipIkRouteDiag2
    {
        const string RigPath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        [Test]
        public void Diag_GetPosePath()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null);
                var adapter = new FingertipIkPoseProviderAdapter(provider);

                UnityEngine.Debug.Log("[DIAG2] adapter.IsActive=" + adapter.IsActive);
                var pose = adapter.GetPose(SeatedHandSide.Right);
                UnityEngine.Debug.Log("[DIAG2] GetPose(Right) null? " + (pose == null));
                if (pose != null)
                {
                    bool valid = HandRigDriver.IsValidControlArray(pose);
                    UnityEngine.Debug.Log("[DIAG2] IsValidControlArray=" + valid);
                    if (!valid)
                        for (int i = 0; i < 20; i++)
                            UnityEngine.Debug.Log("[DIAG2] ch" + i + "=" + pose[i]);
                }

                // Is the router's Awake even running before providers set?
                var router = instance.AddComponent<HandInputRouter>();
                var driver = instance.GetComponentInChildren<HandRigDriver>();
                // Set providers AFTER Awake already ran - use reflection to
                // see whether the router cached a null providers array.
                router.providers = new IHandPoseProvider[] { adapter };
                UnityEngine.Debug.Log("[DIAG2] providers len=" +
                    (router.providers != null ? router.providers.Length : -1));
                typeof(HandInputRouter)
                    .GetMethod("Update", System.Reflection.BindingFlags.NonPublic |
                                System.Reflection.BindingFlags.Instance)
                    .Invoke(router, null);
                UnityEngine.Debug.Log("[DIAG2] activeRight=" +
                    (router.ActiveProviderRight != null ? "set" : "null"));
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }
    }
}
