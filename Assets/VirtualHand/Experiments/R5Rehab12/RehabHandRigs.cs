using UnityEngine;
using Neuralife.VirtualHand;

namespace Neuralife.Rehab
{
    // Only prefab references. Keep the original profiles, textures and mesh data.
    public sealed class RehabHandRigs : ScriptableObject
    {
        public HandRigDriver left;
        public HandRigDriver right;
    }
}
