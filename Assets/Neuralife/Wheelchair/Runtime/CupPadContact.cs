using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Observe the common pad, so a neighbour or the table cannot support the selected cup.
    public sealed class CupPadContact : MonoBehaviour
    {
        Rigidbody expected;
        internal bool Supported { get; private set; }
        internal void Watch(Rigidbody selected)
        {
            expected = selected;
            Supported = false;
        }

        void OnCollisionEnter(Collision c) => OnCollisionStay(c);
        void OnCollisionStay(Collision c)
        {
            if (!expected || c.rigidbody != expected) return;
            // On the pad side, the contact normal points down.
            for (int i=0; i<c.contactCount; ++i)
                if (c.GetContact(i).normal.y < -.85f) { Supported = true; break; }
        }
        void OnCollisionExit(Collision c) { if (c.rigidbody == expected) Supported = false; }
    }
}
