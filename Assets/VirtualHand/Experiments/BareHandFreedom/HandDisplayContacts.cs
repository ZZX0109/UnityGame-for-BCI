using System;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Frictionless projections on a disposable display copy, in tracking-space metres.
    // Translate a chain as a unit to preserve its three measured directions and lengths.
    // No history, so separation, sliding and opening are never latched.
    internal sealed class HandDisplayContacts
    {
        const int Palm = 5;
        const float FingerLimit = .0079f;
        const float WristLimit = .0045f;
        static readonly float[] Radii = { .0092f, .0079f, .0081f, .0077f, .0069f };
        struct Capsule
        {
            public Vector3 a, b;
            public float r;
            public int finger;
        }
        readonly Capsule[] segments = new Capsule[19];
        readonly Vector3[] delta = new Vector3[6];
        readonly Pose[] original = new Pose[BareHandJointFrame.JointCount];
        internal Vector3 WristOffset => delta[Palm];
        internal float Before { get; private set; }
        internal float After { get; private set; }
        internal float MaxCorrection { get; private set; }
        internal void Prepare(Pose[] p, Vector3 dorsal, float width)
        {
            Array.Clear(delta, 0, delta.Length);
            Array.Copy(p,original,p.Length);
            faceNormal = dorsal.normalized;
            handWidth = width;
            Before = After = MaxCorrection = 0;
            float scale = Mathf.Clamp(width / .062f, .65f, 1.4f);
            for (int f = 0; f < 5; f++)
            {
                int first = 2 + 5*f;
                for (int k = 0; k < 3; k++)
                {
                    Vector3 a = p[first+k].position, b = p[first+k+1].position;
                    float r = Radii[f] * scale * (k == 0 ? 1.1f : k == 2 ? .95f : 1);
                    // XR tips mark the skin end, not the centre of a spherical cap.
                    if (k == 2) b = Vector3.MoveTowards(b, a, r * .85f);
                    segments[f*3+k] = new Capsule { a = a, b = b, r = r, finger = f };
                }
                if (f == 0) continue;
                Vector3 basePoint = p[first-1].position, knuckle = p[first].position;
                segments[14+f] = new Capsule
                {
                    a = basePoint - dorsal * (.004f * scale),
                    b = Vector3.Lerp(basePoint, knuckle, .79f) - dorsal * (.004f * scale),
                    r = .013f * scale, finger = Palm
                };
            }
        }

        internal static void Solve(HandDisplayContacts left, HandDisplayContacts right)
        {
            if (left == null && right == null) return;
            bool close = left != null && right != null &&
                (left.segments[16].a - right.segments[16].a).sqrMagnitude < .16f;
            for (int pass = 0; pass < 4; pass++)
            {
                left?.Project(left, pass);
                right?.Project(right, pass);
                if (close) left.Project(right, pass);
            }
        }

        void Project(HandDisplayContacts other, int pass)
        {
            bool self = other == this;
            for (int i = 0; i < (self ? 15 : segments.Length); i++)
            {
                Capsule a = segments[i];
                for (int j = self ? (a.finger+1)*3 : 0; j < other.segments.Length; j++)
                {
                    Capsule b = other.segments[j];
                    // Shared tissue at knuckles and the thumb saddle isn't a collision.
                    if (self && b.finger == Palm && (i % 3 == 0 || i == 1)) continue;
                    Vector3 shift = delta[a.finger] - other.delta[b.finger];
                    float radius = a.r + b.r;
                    // The thumb pad and distal phalanx taper towards the tips.
                    if (self && a.finger == 0 && b.finger != Palm) radius *= .79f;
                    Vector3 gap = Gap(a.a + shift, a.b + shift, b.a, b.b);
                    if (gap.sqrMagnitude >= radius*radius) continue;
                    float depth = radius - gap.magnitude;
                    if (pass == 0)
                    {
                        Before = Mathf.Max(Before, depth);
                        other.Before = Mathf.Max(other.Before, depth);
                        continue;
                    }
                    if (pass == 3)
                    {
                        After = Mathf.Max(After, depth);
                        other.After = Mathf.Max(other.After, depth);
                        continue;
                    }
                    if (gap.sqrMagnitude < 1e-12f) gap = (a.a + a.b) - (b.a + b.b);
                    if (gap.sqrMagnitude < 1e-12f)
                        gap = segments[15].a - segments[18].a;
                    Vector3 correction = gap.normalized * depth;
                    float split = b.finger == Palm && a.finger != Palm ? 1 :
                        a.finger == Palm && b.finger != Palm ? 0 : .5f;
                    Move(a.finger, correction * split);
                    other.Move(b.finger, -correction * (1f - split));
                }
            }
        }

        void Move(int f, Vector3 offset)
        {
            if (f == Palm)
            {
                Vector3 target = Vector3.ClampMagnitude(delta[f] + offset, WristLimit);
                for (int i = 0; i < 5; i++) Move(i, target - delta[f]);
                delta[f] = target;
            }
            else delta[f] = Vector3.ClampMagnitude(delta[f] + offset, FingerLimit);
        }

        // A tapered arm, separate from the palm capsules. Move the hand coherently
        // before allowing a small pad correction. Never move the measured joints.
        internal bool ProtectForearm(Vector3 wrist, Vector3 elbow)
        {
            Vector3 axis = elbow - wrist;
            if (axis.sqrMagnitude < .01f || (original[0].position-wrist).sqrMagnitude > .36f) return false;
            Vector3 end = elbow - axis * .04f;
            float reach = axis.magnitude*.96f;
            Vector3 unit=axis.normalized;
            // A tip that has already gone past the axis cannot choose the normal.
            // Select the near side from the palm centre, then solve the whole
            // hand against the same supporting plane (including the wrist cap).
            Vector3 centre=(segments[15].a+segments[18].a+segments[16].b+segments[17].b)*.25f+WristOffset;
            Vector3 radial=Vector3.ProjectOnPlane(centre-wrist,unit);
            if(radial.sqrMagnitude<1e-7f) radial=Vector3.ProjectOnPlane(faceNormal,unit);
            if(radial.sqrMagnitude<1e-7f) radial=Vector3.Cross(unit,Mathf.Abs(unit.y)<.9f?Vector3.up:Vector3.right);
            // Prefer the local palm contact over the palm centre when sliding
            // across the arm. Stay on the incoming side of the limb.
            Vector3 normal=radial.normalized;
            float nearest=float.MaxValue;
            for(int i=15;i<segments.Length;i++)
            {
                var c=segments[i];
                Vector3 g=Gap(c.a+WristOffset,c.b+WristOffset,wrist,end);
                if(g.sqrMagnitude<nearest && g.sqrMagnitude>.000025f && Vector3.Dot(g,radial)>0)
                { nearest=g.sqrMagnitude; normal=g.normalized; }
            }

            float push=0;
            foreach(var s in segments)
            {
                Vector3 a=s.a+delta[s.finger], b=s.b+delta[s.finger];
                float t=Mathf.Clamp01(Vector3.Dot((a+b)*.5f-wrist,unit)/reach);
                float radius=Mathf.Lerp(.0305f,.044f,t)+s.r;
                float gap=Gap(a,b,wrist,end).magnitude;
                if(gap>=radius+.002f) continue;
                Before=Mathf.Max(Before,radius-gap);
                // Sample the cap and segment interior. A finger around the
                // outside of the arm is allowed to wrap rather than flatten.
                for(int j=0;j<=4;j++)
                {
                    Vector3 v=Vector3.Lerp(a,b,.25f*j)-wrist;
                    float axial=Vector3.Dot(v,unit);
                    v-=unit*Mathf.Clamp(axial,0,reach);
                    float y=Vector3.Dot(normal,v);
                    float square=radius*radius-(v-normal*y).sqrMagnitude;
                    if(square<=0 || v.sqrMagnitude>(radius+.003f)*(radius+.003f)) continue;
                    push=Mathf.Max(push,Mathf.Sqrt(square)-y+.001f);
                }
            }
            if(push<=0) return false;
            Translate(normal * push);
            foreach(var s in segments)
            {
                Vector3 a=s.a+delta[s.finger], b=s.b+delta[s.finger];
                float t=Mathf.Clamp01(Vector3.Dot((a+b)*.5f-wrist,unit)/reach);
                float radius=Mathf.Lerp(.0305f,.044f,t)+s.r;
                After=Mathf.Max(After,radius-Gap(a,b,wrist,end).magnitude);
            }
            return true;
        }

        void Translate(Vector3 amount)
        {
            var move=Vector3.ClampMagnitude(WristOffset+amount,.032f)-WristOffset;
            for(int i=0;i<delta.Length;i++) delta[i]+=move;
        }

        // A continuous palm face fills gaps between metacarpal capsules. Keep
        // the approach side while touching, so a tip crossing the midplane by a
        // few mm is not ejected out of the opposite side on the next frame.
        readonly float[] side = new float[5];
        readonly Vector3[] padPush = new Vector3[5];
        Vector3 faceNormal;
        float handWidth;
        internal void ResetFace() => Array.Clear(side,0,side.Length);
        internal static bool ProtectPalms(HandDisplayContacts l, HandDisplayContacts r)
        {
            if (l == null || r == null) { l?.ResetFace(); r?.ResetFace(); return false; }
            if ((l.original[0].position-r.original[0].position).sqrMagnitude > .16f)
            { l.ResetFace(); r.ResetFace(); return false; }
            // Compute both sides before applying either correction.
            Vector3 a=l.MeasureFace(r), b=r.MeasureFace(l);
            // Share a deep overlap between the wrists before rotating fingers.
            // Avoid cancellation when both hands report the same normal.
            Vector3 direction = a.sqrMagnitude>=b.sqrMagnitude?a:-b;
            if (direction.sqrMagnitude < 1e-12f) return false;
            Vector3 separate=Vector3.ClampMagnitude(direction*.49f,.026f);
            l.ResolveFace(separate);
            r.ResolveFace(-separate);
            return true;
        }

        Vector3 MeasureFace(HandDisplayContacts other)
        {
            var p=other.original;
            Vector3 n=other.faceNormal;
            Vector3 origin=p[0].position+other.WristOffset-n*.003f;
            Vector3 along=Vector3.ProjectOnPlane(p[12].position-p[0].position,n);
            float length=along.magnitude;
            Array.Clear(padPush, 0, padPush.Length);
            if (length < 1e-5f || n.sqrMagnitude < .5f) { ResetFace(); return Vector3.zero; }
            Vector3 across=Vector3.Cross(n,along.normalized);
            along.Normalize();
            Vector3 max=Vector3.zero;
            for(int f=0;f<5;f++)
            {
                var root=segments[3*f].a+delta[f]-origin;
                float sign=side[f];
                float depth=0;
                for(int k=0;k<3;k++)
                {
                    var s=segments[f*3+k];
                    for(int j=0;j<=2;j++)
                    {
                        Vector3 point=Vector3.Lerp(s.a,s.b,j*.5f)+delta[f]-origin;
                        float z=Vector3.Dot(point,along);
                        float x=Mathf.Abs(Vector3.Dot(point,across));
                        float y=Vector3.Dot(point,n);
                        float w=Mathf.Lerp(.37f,.58f,Mathf.Clamp01(z/length))*other.handWidth;
                        float edge=Mathf.Min(w-x,Mathf.Min(z+.009f,length+.005f-z));
                        if(edge<=0 || Mathf.Abs(y)>.031f) continue;
                        float thick=Mathf.Clamp(other.handWidth*.22f,.011f,.018f)+s.r;
                        if(Mathf.Abs(y)>thick+.003f) continue;
                        if(sign==0){
                            float approach=Vector3.Dot(root,n);
                            sign=Mathf.Sign(Mathf.Abs(approach)>.006f?approach:y);
                        }
                        depth=Mathf.Max(depth,(thick-sign*y)*Mathf.SmoothStep(0,1,edge/.008f));
                    }
                }
                side[f]=depth>0?sign:0;
                padPush[f]=n*(sign*depth);
                Before=Mathf.Max(Before,depth);
                if(padPush[f].sqrMagnitude>max.sqrMagnitude)max=padPush[f];
            }
            return max;
        }

        void ResolveFace(Vector3 shift)
        {
            delta[Palm]+=shift;
            for(int f=0;f<5;f++)
            {
                Vector3 v=padPush[f];
                float needed=Mathf.Max(0,v.magnitude-2*Vector3.Dot(shift,v.normalized));
                Vector3 local=delta[f]+shift-delta[Palm];
                if(v.sqrMagnitude>0) local=Vector3.ClampMagnitude(local+v.normalized*needed,.012f);
                After=Mathf.Max(After,Mathf.Max(0,v.magnitude-Vector3.Dot(delta[Palm]+local-delta[f]+shift,v.normalized)));
                delta[f]=delta[Palm]+local;
            }
        }

        // Only called AFTER raw contact sampling, joint ownership and anchor updates.
        // Move palm and wrist together, then project each finger chain independently.
        internal bool Constrain(DailySurfaces surfaces, Transform space, Vector3 elbow)
        {
            Vector3 wrist = original[0].position;
            Vector3 palm = space.TransformPoint((segments[15].a+segments[18].b)*.5f);
            Vector3 axis = (elbow-wrist).normalized;
            Vector3 shift = Vector3.zero;
            Vector3 Probe(Vector3 point, float radius,bool metacarpal=false,int tip=-1) => space.InverseTransformVector(
                surfaces.Push(space.TransformPoint(point),radius,palm,metacarpal,tip));
            void Check(ref Vector3 best, Vector3 candidate)
            {
                if (candidate.sqrMagnitude > best.sqrMagnitude) best = candidate;
            }
            float palmPad=0;
#if UNITY_EDITOR
            // Isolate the proximal web. Do not increase fingertip radii.
            palmPad=surfaces.TestPalmPadding;
#endif
            for (int pass=0;pass<3;pass++)
            {
                var at = wrist+WristOffset+shift;
                var push = Probe(at,.023f);
                Check(ref push,Probe(at+axis*.031f,.024f));
                Check(ref push,Probe(at+axis*.056f,.018f));
                for (int i=15;i<19;i++)
                {
                    var s = segments[i];
                    Check(ref push,Probe(s.a+WristOffset+shift,s.r+palmPad,true));
                    Check(ref push,Probe(s.b+WristOffset+shift,s.r+palmPad,true));
                    Check(ref push,Probe((s.a+s.b)*.5f+WristOffset+shift,s.r+palmPad,true));
                }
                if (push.sqrMagnitude < 1e-10f) break;
                shift = Vector3.ClampMagnitude(shift+push,.055f);
            }
            for (int i=0;i<delta.Length;i++) delta[i] += shift;
            bool moved = shift.sqrMagnitude > 1e-10f;
            for (int f=0;f<5;f++)
            {
                var start = delta[f];
                for (int pass=0;pass<3;pass++)
                {
                    var push = Vector3.zero;
                    for (int k=0;k<3;k++)
                    {
                        var s = segments[f*3+k];
                        Check(ref push,Probe(s.a+delta[f],s.r));
                        Check(ref push,Probe((s.a+s.b)*.5f+delta[f],s.r));
                        Check(ref push,Probe(s.b+delta[f],s.r,false,k==2?f:-1));
                    }
                    if (push.sqrMagnitude < 1e-10f) break;
                    delta[f] = start + Vector3.ClampMagnitude(delta[f]-start+push,.022f);
                }
                moved |= (delta[f]-start).sqrMagnitude > 1e-10f;
            }
            return moved;
        }

        internal void Apply(Pose[] display)
        {
            Array.Copy(original,display,display.Length);
            for (int f = 0; f < 5; f++)
            {
                MaxCorrection = Mathf.Max(MaxCorrection, delta[f].magnitude);
                for (int k = 0; k < 4; k++)
                    display[2 + f * 5 + k].position += delta[f] - WristOffset;
            }
        }

        internal static Vector3 Gap(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 u = b - a, v = d - c, w = a - c;
            float uu = u.sqrMagnitude, vv = v.sqrMagnitude;
            float uv = Vector3.Dot(u, v), uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
            float det = uu*vv - uv*uv;
            float s = det > 1e-15f ? Mathf.Clamp01((uv*vw - vv*uw) / det) : 0;
            float t = vv > 1e-10f ? Mathf.Clamp01((uv*s + vw) / vv) : 0;
            if (uu > 1e-10f) s = Mathf.Clamp01((uv*t - uw) / uu);
            return w + u*s - v*t;
        }
    }
}
