// H05-102 r5 (hour19 rework): diagnostic variant - prints the router's
// internal state at each step.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipIkRouteDiag
    {
        const string RigPath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        [Test]
        public void Diag_RouterState()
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
                var router = instance.AddComponent<HandInputRouter>();

                var driver = instance.GetComponentInChildren<HandRigDriver>();
                UnityEngine.Debug.Log("[DIAG] driver found: " + (driver != null)
                    + " mirrored=" + (driver != null && driver.IsMirrored));

                router.providers = new IHandPoseProvider[] { adapter };
                UnityEngine.Debug.Log("[DIAG] providers set, len=" + router.providers.Length);

                typeof(HandInputRouter)
                    .GetMethod("Update", System.Reflection.BindingFlags.NonPublic |
                                System.Reflection.BindingFlags.Instance)
                    .Invoke(router, null);
                UnityEngine.Debug.Log("[DIAG] after Update: activeRight=" +
                    (router.ActiveProviderRight != null
                        ? router.ActiveProviderRight.ProviderName : "null"));
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }
    }
}
