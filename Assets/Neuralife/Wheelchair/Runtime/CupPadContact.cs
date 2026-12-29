using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Keep support for sleeping cups across hand and selection changes.
    public sealed class CupPadContact : MonoBehaviour
    {
        readonly HashSet<Rigidbody> resting = new HashSet<Rigidbody>();
        // PhysX may retire a compound pair without a final exit on the same
        // collider. Reject cached hits only when *all* active hulls are now
        // separated. Broad phase overlap never creates support or a score.
        readonly List<Collider> hulls = new List<Collider>(6);
        Collider surface;
        bool StillNear(Rigidbody cup,bool supporting)
        {
            if(!cup || !cup.gameObject.activeInHierarchy) return false;
            if(!surface) surface=GetComponent<MeshCollider>();
            if(!surface || !surface.enabled) return false;
            cup.GetComponentsInChildren(false,hulls);
            foreach(var part in hulls)
            {
                if(!part.enabled || part.isTrigger || part.attachedRigidbody!=cup) continue;
                var bounds=surface.bounds;
                // Solver margins can report the handle of a neighbour hovering
                // just above an empty disk. Only use the skin for the owner
                // whose footprint, height and stability are checked separately.
                if(supporting) bounds.Expand(2*(surface.contactOffset+part.contactOffset));
                if(bounds.Intersects(part.bounds)) return true;
            }
            return false;
        }
        internal bool Supports(Rigidbody cup) => resting.Contains(cup) && StillNear(cup,true);
        internal bool Occupied
        {
            get
            {
                foreach(var body in resting) if(StillNear(body,false)) return true;
                return false;
            }
        }
        #if UNITY_EDITOR
        internal string Diagnostic()
        {
            string result="";
            foreach(var body in resting)
            {
                if(!body) { result+="destroyed ";continue; }
                result+=body.name+" "+body.position.ToString("F5")+" "+body.isKinematic+" skin="+StillNear(body,true)+" overlap="+StillNear(body,false);
                foreach(var part in body.GetComponentsInChildren<Collider>())
                    result+=" "+part.name+":"+part.bounds.Intersects(GetComponent<MeshCollider>().bounds);
            }
            return result;
        }
        #endif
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
