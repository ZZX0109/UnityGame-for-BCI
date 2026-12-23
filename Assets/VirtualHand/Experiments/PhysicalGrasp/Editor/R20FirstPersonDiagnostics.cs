// R20 first-person diagnostics: dump the real world pose of both hand rigs
// and both palms so the presentation layer can be derived from facts.
// Run: Tools > Neuralife > R20 First-Person Diagnostics (menu item).
// Read-only: prints to console, changes nothing.
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp.Editor
{
    public static class R20FirstPersonDiagnostics
    {
        [MenuItem("Tools/Neuralife/R20 First-Person Diagnostics")]
        public static void Run()
        {
            foreach (var rig in Object.FindObjectsByType<HandRigDriver>(
                         FindObjectsSortMode.None))
            {
                var root = rig.transform;
                var fwd = root.forward;
                var up = root.up;
                Debug.Log("[R20Diag] rig=" + root.name +
                          " pos=" + root.position.ToString("F3") +
                          " fwd=" + fwd.ToString("F3") +
                          " up=" + up.ToString("F3"));
                // Palm landmark: middle-finger root is the fingertip direction;
                // the wrist bone is the base. Palm normal ~ cross(finger, side).
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.StartsWith("middle1.") || t.name.StartsWith("wrist") ||
                        t.name.StartsWith("index1."))
                        Debug.Log("[R20Diag]   bone " + t.name +
                                  " pos=" + t.position.ToString("F3"));
                }
            }
        }
    }
}
#endif
