using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Metre-space queries. A compound hollow vessel has ONE outer envelope for
    // the hand; its individual wall colliders still govern rigid-body physics.
    internal sealed class DailySurfaces
    {
        internal sealed class Surface
        {
            internal Transform frame;
            internal Vector3 offset, half, center;
            internal Quaternion rotation, inverse;
            internal bool round, table, deck, jug;
            internal float reach;

            internal void Refresh()
            {
                rotation = frame.rotation;
                inverse = Quaternion.Inverse(rotation);
                center = frame.position + rotation * offset;
                reach = half.magnitude + .035f;
            }

            // Signed Euclidean distance, including a stable outward normal inside.
            internal float Distance(Vector3 point, out Vector3 normal, int deckSide = 0)
            {
                Vector3 p = inverse * (point-center);
                float x = Mathf.Abs(p.x)-half.x, y = Mathf.Abs(p.y)-half.y, z = Mathf.Abs(p.z)-half.z;
                if ((table || (deck && deckSide != 0)) && x <= 0 && z <= 0)
                {
                    int side = table ? 1 : deckSide;
                    normal = rotation * (Vector3.up * side);
                    return side * p.y - half.y;
                }
                Vector3 lateral;
                if (round)
                {
                    lateral = new Vector3(p.x,0,p.z);
                    float radius = lateral.magnitude;
                    lateral = radius > 1e-6f ? lateral/radius : Vector3.right;
                    float neck = jug ? .005f * Mathf.Min(Mathf.InverseLerp(.058f,.075f,p.y),
                        Mathf.InverseLerp(.092f,.082f,p.y)) : 0;
                    x = radius - half.x + neck;
                    z = float.NegativeInfinity;
                }
                else lateral = Vector3.right * Mathf.Sign(p.x);
                var up = Vector3.up * Mathf.Sign(p.y);
                var forward = Vector3.forward * Mathf.Sign(p.z);
                float d = Mathf.Max(x,Mathf.Max(y,z));
                if (d <= 0)
                {
                    normal = rotation * (d == x ? lateral : d == y ? up : forward);
                    return d;
                }
                var v = lateral*Mathf.Max(0,x) + up*Mathf.Max(0,y) + forward*Mathf.Max(0,z);
                normal = rotation * (v/d);
                normal.Normalize();
                return v.magnitude;
            }
        }

        // A swivel around the shoulder-to-wrist line preserves both segment
        // lengths and the tracked hand pose. Only the displayed elbow moves.
        internal bool ClearArm(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 outward,
                               out Vector3 result) =>
            ClearArm(table,shoulder,elbow,wrist,outward,out result);

        internal static bool ClearArm(Surface top, Vector3 shoulder, Vector3 elbow, Vector3 wrist,
                                      Vector3 outward, out Vector3 result)
        {
            result=elbow;
            if(top==null)return false;
            var toLocal=top.inverse;
            Vector3 e=toLocal*(elbow-top.center), w=toLocal*(wrist-top.center);
            // Bound the exposed proximal skin by a tapered envelope. The
            // final 85 mm are the tracked wrist, with separate hand probes.
            const float elbowRadius=.053f, wristRadius=.029f;
            if(e.y>=top.half.y+elbowRadius && w.y>=top.half.y+wristRadius)return false;
            if(w.y < -top.half.y && e.y < -top.half.y)return false;
            float length=Vector3.Distance(wrist,elbow);
            if(length<=.085f)return false;
            float start=0, end=1-.085f/length;
            bool Clip(float a,float b,float half)
            {
                float delta=b-a;
                half+=elbowRadius;
                if(Mathf.Abs(delta)<1e-6f)return Mathf.Abs(a)<=half;
                float p=(-half-a)/delta,q=(half-a)/delta;
                start=Mathf.Max(start,Mathf.Min(p,q));
                end=Mathf.Min(end,Mathf.Max(p,q));
                return start<=end;
            }
            if(!Clip(e.x,w.x,top.half.x) || !Clip(e.z,w.z,top.half.z))return false;
            float Height(float t)=>(top.half.y+Mathf.Lerp(elbowRadius,wristRadius,t)-w.y*t)/(1-t);
            float rise=Mathf.Max(Height(start),Height(end))-e.y;
            if(rise<=1e-5f)return false;

            Vector3 axis=(wrist-shoulder).normalized;
            Vector3 up=Vector3.ProjectOnPlane(top.rotation*Vector3.up,axis);
            float vertical=up.magnitude;
            if(vertical<1e-4f || axis.sqrMagnitude<.99f)return false;
            up/=vertical;
            Vector3 radial=Vector3.ProjectOnPlane(elbow-shoulder,axis);
            float radius=radial.magnitude;
            if(radius<1e-5f)return false;
            Vector3 tangent=Vector3.Cross(axis,up);
            float sign=Vector3.Dot(tangent,radial);
            if(Mathf.Abs(sign)<1e-5f)sign=Vector3.Dot(tangent,outward);
            float height=Mathf.Min(radius,Vector3.Dot(radial,up)+rise/vertical);
            float lateral=Mathf.Sqrt(Mathf.Max(0,radius*radius-height*height));
            result=elbow-radial+up*height+tangent*(Mathf.Sign(sign)*lateral);
            return (result-elbow).sqrMagnitude>1e-10f;
        }

        readonly List<Surface> solids = new List<Surface>();
        readonly Dictionary<Collider,Surface> grips = new Dictionary<Collider,Surface>();
        Surface deck, table;
        const float PalmAllowanceM=.0051f;
        bool protectPalm;
        // Only the outer fingers use the radial fit of the bound mesh. The
        // inner chains need their existing display clearance at the vessel.
        const int EdgeDigits=(1<<1)|(1<<4);
        internal int VesselTipMask { get; private set; }
        internal void Build(DailyWorld world)
        {
            solids.Clear(); grips.Clear();
            protectPalm=world.Vessels && world.ProtectPalm;
            VesselTipMask=protectPalm?EdgeDigits:0;
            deck = table = null;
            if (world.Vessels)
                for (int id=1;id<=2;id++)
                {
                    var s = new Surface { frame=world.Bodies[id].transform, offset=Vector3.up*.094f,
                        half=new Vector3(.045f,.094f,.045f), round=true, jug=id==2 };
                    solids.Add(s);
                    for (int i=0;i<world.Grips.Count;i++) if (world.Ids[i]==id) grips.Add(world.Grips[i],s);
                }
            foreach (var c in world.Root.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger || world.Vessels && c.attachedRigidbody) continue;
                var t = c.transform;
                var s = new Surface { frame=t, table=c==world.Table, deck=c==world.Deck };
                if (c is BoxCollider box)
                {
                    s.half = Vector3.Scale(t.lossyScale,box.size)*.5f;
                    s.offset = Vector3.Scale(t.lossyScale,box.center);
                }
                else if (c is MeshCollider mesh && mesh.sharedMesh && t.localScale != Vector3.one)
                {
                    s.round = true;
                    s.half = Vector3.Scale(t.lossyScale,mesh.sharedMesh.bounds.extents);
                }
                else continue; // Irregular potato hulls use PhysX directly for contact.
                solids.Add(s);
                if (s.deck) deck = s;
                if (s.table) table = s;
                if (world.Grips.Contains(c)) grips.Add(c,s);
            }
            Refresh();
        }

        internal void Refresh() { foreach (var s in solids) s.Refresh(); }

        // Continuation only: the deck and the two rails are welded. A hand
        // turning under its own rail can transfer load to the adjacent underside.
        internal bool UnderRail(int id, Vector3 point, out float gap, out Vector3 contact, out Vector3 normal)
        {
            gap = .02f;
            contact = normal = Vector3.zero;
            if (deck == null || (id != 1 && id != 2)) return false;
            var local = deck.inverse*(point-deck.center);
            float inward = deck.half.x - local.x*(id == 1 ? -1 : 1);
            if (inward < 0 || inward > .095f || Mathf.Abs(local.z) > deck.half.z) return false;
            float d = -local.y-deck.half.y;
            if (d < -.005f || d >= .004f) return false;
            normal = deck.rotation * Vector3.down;
            contact = point-normal*d;
            if (table != null && table.Distance(contact,out _) < .014f) return false;
            gap = Mathf.Max(0,d);
            return true;
        }

        // One query per enabled collider and pass, never retained across a
        // transform update. Wall segments share an envelope but not a PhysX gap.
        internal readonly struct GripQuery
        {
            readonly Collider shape;
            readonly Surface surface;
            readonly bool compound;

            internal GripQuery(Collider c, Surface s)
            {
                shape=c;
                surface=s;
                compound=s!=null && s.frame!=c.transform;
            }

            internal bool Sample(Vector3 p,out float gap,out Vector3 q,out Vector3 normal)
            {
                q=shape.ClosestPoint(p);
                gap=Vector3.Distance(p,q);
                if(surface==null)
                {
                    normal=gap>.00001f ? (p-q)/gap : (p-shape.bounds.center).normalized;
                    // Spherical pads face away from the common rigid body.
                    if(shape is SphereCollider && shape.attachedRigidbody)
                    {
                        Vector3 axis=shape.bounds.center-shape.attachedRigidbody.position;
                        if(axis.sqrMagnitude>1e-8f) normal=axis.normalized;
                    }
                    return true;
                }
                float d=surface.Distance(p,out normal);
                if(d<-.007f || d>.001f && gap==0) return false;
                // Exclude end faces, inner walls and deep interior samples.
                if(surface.round && Mathf.Abs((surface.inverse*normal).y)>.5f) return false;
                if(compound && d<-.0015f) return false;
                q=p-normal*d;
                return true;
            }
        }

        internal GripQuery PrepareGrip(Collider c)
        {
            grips.TryGetValue(c,out var surface);
            return new GripQuery(c,surface);
        }

        internal bool Grip(Collider c,Vector3 p,out float gap,out Vector3 q,out Vector3 normal)
            => PrepareGrip(c).Sample(p,out gap,out q,out normal);

#if UNITY_EDITOR
        internal bool TestFullScan { get; set; }
#endif

#if UNITY_EDITOR
        internal float TestVesselPadding { get; set; }
        internal float TestPalmPadding { get; set; }
        internal int TestDistalDigits { set => VesselTipMask=protectPalm?value:0; }
#endif
        internal Vector3 Push(Vector3 p, float radius, Vector3 palm, bool metacarpal=false,int tip=-1)
        {
            Vector3 push = Vector3.zero;
            float depth = 0;
            foreach (var s in solids)
            {
                if ((p-s.center).sqrMagnitude > s.reach*s.reach) continue;
                int side = s.deck ? ((s.inverse*(palm-s.center)).y < 0 ? -1 : 1) : 0;
                if (side < 0 && table != null)
                {
                    // Near the table there is no room below the tray. Direct an
                    // approaching hand out of the gap, never through either plane.
                    var local = s.inverse*(p-s.center);
                    var bottom = p - s.rotation * (Vector3.up*(local.y+s.half.y));
                    if (Mathf.Abs(local.z)<s.half.z+radius && Mathf.Abs(local.x)<s.half.x+radius &&
                        table.Distance(bottom,out _) < 2*radius && local.y > -s.half.y-radius)
                    {
                        float sign = Mathf.Sign((s.inverse*(palm-s.center)).x);
                        return s.rotation * (Vector3.right*(sign*(s.half.x+radius)-local.x));
                    }
                }
                // Only the vessel-facing palm samples need extra allowance.
                // Keep the table, wrist, fingertips and raw grip queries unchanged.
                float reach=protectPalm && metacarpal && s.round ? radius+PalmAllowanceM : radius;
                // Only change the last capsule sample. TrackedPalmBinding maps
                // the skin using a 77 mm reference, while display capsules use
                // 62 mm. Keep both ends of the real finger and all raw queries.
                if(s.round && tip>=0 && (VesselTipMask&(1<<tip))!=0)
                    reach*=.062f/.077f;
                float overlap = reach - s.Distance(p,out var n,side);
#if UNITY_EDITOR
                // Display only. The study never changes raw Grip or physics.
                if (s.round && radius<.014f) overlap += TestVesselPadding;
#endif
                if (overlap <= depth) continue;
                depth = overlap;
                push = n*depth;
            }
            return push;
        }
    }
}
