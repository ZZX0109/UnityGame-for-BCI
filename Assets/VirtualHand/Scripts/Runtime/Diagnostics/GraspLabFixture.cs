using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Resettable fixture component for the Grasp Lab scene: remembers the
    /// authored local poses of the registered props and restores them on
    /// ResetFixture(). Purely diagnostic — not part of the production runtime.
    /// </summary>
    public sealed class GraspLabFixture : MonoBehaviour
    {
        [Serializable]
        public sealed class PropEntry
        {
            public Transform prop;
            public Vector3 initialLocalPosition;
            public Quaternion initialLocalRotation;
            public Vector3 initialLocalScale;
        }

        public GraspLabShape shapeKind = GraspLabShape.Block;
        public List<PropEntry> props = new List<PropEntry>();

        public enum GraspLabShape { Sphere, Cylinder, Block }

        /// <summary>Restores every registered prop to its authored local pose.</summary>
        public void ResetFixture()
        {
            foreach (var entry in props)
            {
                if (entry == null || entry.prop == null)
                {
                    continue;
                }
                entry.prop.localPosition = entry.initialLocalPosition;
                entry.prop.localRotation = entry.initialLocalRotation;
                entry.prop.localScale = entry.initialLocalScale;
            }
        }
    }
}
