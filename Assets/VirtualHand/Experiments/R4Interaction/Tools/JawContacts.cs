using UnityEngine;

namespace Neuralife.R4Interaction
{
    public sealed class JawContacts : MonoBehaviour
    {
        public struct Patch
        {
            internal TipContact Contact;
            public int Id => Contact.Id;
            public Vector3 World => new Vector3(Contact.X,Contact.Y,Contact.Z);
            public float Dot => Contact.Dot;
            public float Depth => Contact.Depth;
            public bool WorkingFace => Contact.WorkingFace;
        }
        public readonly Patch[] Tips=new Patch[2];
        readonly Collider[] pads=new Collider[2], arms=new Collider[2];
        ToolSpec spec;

        public void Build(ToolSpec value)
        {
            spec=value;
            for(int j=0;j<2;j++)
            {
                Color steel=new Color(.58f,.73f,.81f);
                pads[j]=DeskProp.Part(transform,PrimitiveType.Cube,
                    new Vector3(spec.Pad,spec.PadHeight,spec.Thickness),Vector3.zero,steel);
                arms[j]=DeskProp.Part(transform,PrimitiveType.Cube,
                    new Vector3(spec.Reach-.03f-spec.Pad*.5f,.009f,spec.Thickness),Vector3.zero,steel);
            }
            SetGap(spec.Max);
        }
        public void SetGap(float gap)
        {
            for(int j=0;j<2;j++)
            {
                float z=(j==0?-1:1)*(gap+spec.Thickness)*.5f;
                pads[j].transform.localPosition=new Vector3(-spec.Reach,spec.OffsetY,z);
                // Keep the shank outside the working face, joined to the grip.
                float x=-.5f*(spec.Reach+.03f-spec.Pad*.5f);
                var anchor=new Vector3(-.03f,spec.OffsetY*.5f,z*.38f);
                var end=new Vector3(-spec.Reach+spec.Pad*.5f,spec.OffsetY,z);
                var arm=arms[j].transform;
                arm.localPosition=new Vector3(x,(anchor.y+end.y)*.5f,(anchor.z+end.z)*.5f);
                arm.localRotation=Quaternion.FromToRotation(Vector3.left,end-anchor);
                arm.localScale=new Vector3(Vector3.Distance(anchor,end),.009f,spec.Thickness);
            }
        }
        TipBatchClock clock;
        public bool Current => clock.Current(Time.fixedTimeAsDouble,Time.fixedDeltaTime);
        public void Clear()
        {
            clock=default;
            Tips[0]=Tips[1]=default;
        }
        public bool TryTake(out Patch left,out Patch right)
        {
            bool current=clock.Consume(Time.fixedTimeAsDouble,Time.fixedDeltaTime);
            left=current?Tips[0]:default;
            right=current?Tips[1]:default;
            Tips[0]=Tips[1]=default;
            return current;
        }

        void OnCollisionEnter(Collision hit) => OnCollisionStay(hit);
        void OnCollisionStay(Collision hit)
        {
            if(!hit.rigidbody || !hit.rigidbody.TryGetComponent<DeskProp>(out var item) || !item.Spec.ToolTarget) return;
            if(!clock.Note(Time.fixedTimeAsDouble,out bool first)) return;
            if(first) Tips[0]=Tips[1]=default;
            for(int i=0;i<hit.contactCount;i++)
            {
                var c=hit.GetContact(i);
                int j=c.thisCollider==pads[0]?0:c.thisCollider==pads[1]?1:-1;
                if(j<0) continue;
                // Contact normal points towards this collider. Reject pad backs and edges.
                float facing=Vector3.Dot(c.normal,transform.forward)*(j==0?-1:1);
                var point=transform.InverseTransformPoint(c.point);
                if(Mathf.Abs(point.x+spec.Reach)>spec.Pad*.5f ||
                    Mathf.Abs(point.y-spec.OffsetY)>spec.PadHeight*.5f) continue;
                Tips[j].Contact.Include(item.Spec.Id,c.separation,facing,c.point.x,c.point.y,c.point.z);
            }
        }
    }
}
