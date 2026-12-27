using UnityEngine;

namespace Neuralife.VirtualHand.TrackedTasks
{
    // Passive, unilateral contact. Only TrackedDesk.Contact can authorise a grasp.
    // XR Hands palm coordinates are local to this pose (the palm faces local -Y).
    internal sealed class TrackedBarriers
    {
        readonly Rigidbody[] parts=new Rigidbody[16];
        readonly CapsuleCollider[] segments=new CapsuleCollider[15];
        readonly int side;
        readonly Vector3[] tips=new Vector3[5],chain=new Vector3[15];
        readonly float[] radii=new float[5];
        Pose palm;
        bool valid;
        public void Sample(Pose pose,Vector3[] input,float[] sizes,Vector3[] joints)
        {
            valid=true;
            palm=pose;
            input.CopyTo(tips,0);
            sizes.CopyTo(radii,0);
            joints.CopyTo(chain,0);
        }
        const float Skin=.002f;
        static readonly Vector3 palmSize=new Vector3(.074f,.018f,.084f);
        // Project the same palm box used for passive contact on the surface normal.
        static float PalmExtent(Quaternion rotation,Vector3 axis)
        {
            var local=Quaternion.Inverse(rotation)*axis;
            return Vector3.Dot(palmSize,new Vector3(Mathf.Abs(local.x),Mathf.Abs(local.y),Mathf.Abs(local.z)))*.5f;
        }

        internal static float PalmGap(TrackedDesk.Contact prop,Pose hand)
        {
            float centre=prop.Gap(hand.position,0,out var axis);
            return centre-PalmExtent(hand.rotation,axis);
        }

        // Raw tracked hand, before passive bodies are pushed out of props.
        // The stream ends at the cup opening. Nothing below it can occlude it.
        internal bool BlocksStream(Vector3 lip,Vector3 impact,float radius)
        {
            if(!valid) return false;
            var inverse=Quaternion.Inverse(palm.rotation);
            var delta=impact-lip;
            var box=new Bounds(Vector3.zero,palmSize+Vector3.one*(2*radius));
            var start=inverse*(lip-palm.position);
            if(box.Contains(start) || (box.IntersectRay(new Ray(start,inverse*delta),out float t) &&
                t*t<=delta.sqrMagnitude)) return true;
            for(int f=0;f<5;f++)
            {
                var a=tips[f];
                if(HandRigDriver.SegmentDistance(lip,impact,a,a)<=radius+radii[f]) return true;
                for(int k=0;k<3;k++)
                {
                    var b=chain[f*3+k];
                    float length2=(b-a).sqrMagnitude;
                    if(length2>1e-8f && length2<.09f*.09f &&
                        HandRigDriver.SegmentDistance(lip,impact,a,b)<=radius+HandDisplayContacts.SegmentRadius(radii[f],k))
                        return true;
                    a=b;
                }
            }
            return false;
        }

        public TrackedBarriers(int hand) { side=hand; }

        public void Hide()
        {
            valid=false;
            foreach(var p in parts) if(p && p.gameObject.activeSelf) p.gameObject.SetActive(false);
        }

        public void Clear()
        {
            Hide();
            foreach(var p in parts) if(p)
            {
                if(Application.isPlaying) Object.Destroy(p.gameObject);
                else Object.DestroyImmediate(p.gameObject);
            }
        }

        Rigidbody Create(int i)
        {
            var go=new GameObject(i==0?"Tracked palm "+side:"Tracked digit "+side+"/"+(i-1));
            go.SetActive(false);
            var body=parts[i]=go.AddComponent<Rigidbody>();
            body.isKinematic=true;
            body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
            if(i==0)
            {
                var box=go.AddComponent<BoxCollider>();
                box.size=palmSize;
                box.contactOffset=.0005f;
            }
            else
            {
                var segment=segments[i-1]=go.AddComponent<CapsuleCollider>();
                segment.direction=2;
                segment.contactOffset=.0005f;
            }
            return body;
        }

        public void Update(TrackedDesk desk)
        {
            if(!valid) return;
            Place(desk,0,palm.position,palm.rotation,0,0);
            for(int f=0;f<5;f++)
            {
                var a=tips[f];
                for(int k=0;k<3;k++)
                {
                    int index=f*3+k;
                    var b=chain[index];
                    var diff=b-a;
                    float length=diff.magnitude;
                    if(length>.0001f && length<.09f)
                    {
                        float radius=HandDisplayContacts.SegmentRadius(radii[f],k);
                        Place(desk,index+1,(a+b)*.5f,Quaternion.FromToRotation(Vector3.forward,diff),length*.5f,radius);
                    }
                    else if(parts[index+1]) parts[index+1].gameObject.SetActive(false);
                    a=b;
                }
            }
        }

        void Place(TrackedDesk desk,int i,Vector3 pos,Quaternion q,float half,float r)
        {
            var part=parts[i]?parts[i]:Create(i);
            bool active=part.gameObject.activeSelf;
            bool palm=i==0;
            var segment=q*Vector3.forward*half;
            float extent=palm?.058f:half+r;
            if(palm)
            {
                float height=PalmExtent(q,Vector3.up);
                pos.y+=desk.TablePush(pos,height);
            }
            else
            {
                pos.y+=Mathf.Max(desk.TablePush(pos-segment,r),desk.TablePush(pos+segment,r));
                var capsule=segments[i-1];
                if(Mathf.Abs(capsule.radius-r)>.0001f) capsule.radius=r;
                float height=2*(half+r);
                if(Mathf.Abs(capsule.height-height)>.00025f) capsule.height=height;
            }
            // A tracking jump must not sweep a virtual hand across the entire desk.
            var previous=part.position;
            if(active && (pos-previous).sqrMagnitude>.06f*.06f)
            {
                part.gameObject.SetActive(false);
                return;
            }
            for(int j=0;j<desk.Objects.Count;j++)
            {
                var c=desk.Objects[j];
                var p=c.item;
                float range=extent+p.Size.magnitude*.5f+.025f;
                if((p.Position-pos).sqrMagnitude>range*range) continue;
                // A stationary hand must not back away as a free object falls or rolls
                // against it. The PhysX contact, not the tracking stream, bears its load.
                bool carried=p.Held && (p.Holder==(SeatedHandSide)side || p.SecondHolder==(SeatedHandSide)side);
                if(!carried && active && (pos-previous).sqrMagnitude<1e-10f && Quaternion.Angle(q,part.rotation)<.1f)
                    continue;
                // Stop the sensor proxy at the near wall. Do not materialise inside
                // a hollow vessel, or let raw finger compression launch the prop.
                var normal=Vector3.zero;
                float gap=1;
                if(palm)
                {
                    float centreGap=c.Gap(pos,0,out var axis);
                    if(!active && centreGap<0) return;
                    gap=centreGap-PalmExtent(q,axis);
                    normal=axis;
                }
                else
                {
                    if(c.Guarded)
                    {
                        // Check the actual radial extremum between discrete samples
                        // before projecting the passive capsule. Tracking stays untouched.
                        var inv=Quaternion.Inverse(p.Rotation);
                        var a=inv*(pos-segment-p.Position);
                        var b=inv*(pos+segment-p.Position);
                        if(CupGuard.ClosestSide(a.x,a.y,a.z,b.x,b.y,b.z,p.Size.y*.5f,out var t))
                            gap=c.Gap(pos+segment*(2*t-1),r,out normal);
                        if(active)
                        {
                            var previousSegment=part.rotation*Vector3.forward*half;
                            if(c.CrossedSolid(inv*(previous-previousSegment-p.Position),a) ||
                               c.CrossedSolid(inv*(previous+previousSegment-p.Position),b))
                            {
                                part.gameObject.SetActive(false);
                                return;
                            }
                        }
                    }
                    for(int s=-2;s<=2;s++)
                    {
                        float g=c.Gap(pos+segment*(s*.5f),r,out var n);
                        if(g<gap) { gap=g; normal=n; }
                    }
                }
                float clearance=Skin;
                if(carried)
                {
                    // Leave room for the spring-driven wall over this fixed step.
                    clearance+=.002f+Mathf.Max(0,Vector3.Dot(c.Travel,normal))+
                        p.Body.angularVelocity.magnitude*Time.fixedDeltaTime*range*.5f;
                }
                if(gap>=clearance) continue;
                if(!active && gap<-(palm?.009f:r)) return;
                float retreat=clearance-gap;
                if(active && !carried && p.Body.velocity.sqrMagnitude>.0001f)
                {
                    float inward=Vector3.Dot(previous-pos,normal);
                    retreat=Mathf.Min(retreat,Mathf.Max(0,inward));
                }
                pos+=normal*retreat;
            }
            if(!active)
            {
                part.transform.SetPositionAndRotation(pos,q);
                part.gameObject.SetActive(true);
            }
            else
            {
                part.position=pos;
                part.rotation=q;
            }
        }
    }
}
