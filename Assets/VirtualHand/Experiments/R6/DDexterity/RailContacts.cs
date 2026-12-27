using UnityEngine;

namespace Neuralife.R6
{
    // Attached only to the dynamic payload. Unity supplies a manifold impulse, not
    // per-point normal forces. Each partner has one planar contact patch here.
    public sealed class RailContacts : MonoBehaviour
    {
        internal Collider Left,Right,Table;
        internal double Thumb,Opposing,Support;
        internal float Depth;
        internal void Clear(){Thumb=Opposing=Support=0;Depth=0;}
        void OnCollisionEnter(Collision collision)=>Read(collision);
        void OnCollisionStay(Collision collision)=>Read(collision);
        void Read(Collision c){
            if(c.contactCount==0)return;
            for(int i=0;i<c.contactCount;i++)
                Depth=Mathf.Max(Depth,-c.GetContact(i).separation);
            var normal=c.GetContact(0).normal;
            double load=Mathf.Abs(Vector3.Dot(normal,c.impulse))/RailTrial.Dt;
            if(c.collider==Left)Thumb+=load;
            else if(c.collider==Right)Opposing+=load;
            else if(c.collider==Table && normal.y>.5f)Support+=load;
        }
    }
}
