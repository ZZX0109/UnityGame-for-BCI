using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Keep support for sleeping cups across hand and selection changes.
    public sealed class CupPadContact : MonoBehaviour
    {
        readonly HashSet<Rigidbody> resting = new HashSet<Rigidbody>();
        internal bool Supports(Rigidbody cup) => resting.Contains(cup);
        internal bool Occupied => resting.Count != 0;
        internal void Clear() => resting.Clear();
        void OnDisable() => Clear();

        void OnCollisionEnter(Collision c) => OnCollisionStay(c);
        void OnCollisionStay(Collision c)
        {
            if (!c.rigidbody) return;
            // On the pad side, the contact normal points down.
            for (int i=0; i<c.contactCount; ++i)
                if (c.GetContact(i).normal.y < -.85f) { resting.Add(c.rigidbody); return; }
            resting.Remove(c.rigidbody);
        }
        void OnCollisionExit(Collision c) => resting.Remove(c.rigidbody);
    }
}
