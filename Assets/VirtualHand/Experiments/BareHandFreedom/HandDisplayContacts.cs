using System;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Frictionless projections on a disposable display copy, in tracking-space metres.
    // Preserve measured lengths. The thumb saddle stays with the palm during desk contact.
    // No history, so separation, sliding and opening are never latched.
    internal sealed class HandDisplayContacts
    {
        const int Palm = 5;
        const float FingerLimit = .0079f;
        const float WristLimit = .0045f;
        static readonly float[] Radii = { .0092f, .0079f, .0081f, .0077f, .0069f };
        internal const float MaxPadPush=.014f;
        internal static float PadRadius(int finger,float width) =>
            Radii[finger]*Mathf.Clamp(width/.062f,.65f,1.4f)*.95f;

        struct Capsule
        {
            public Vector3 a, b;
            public float r;
            public int finger;
        }
        readonly Capsule[] segments = new Capsule[19];
        readonly Vector3[] delta = new Vector3[6];
        internal readonly Pose[] BeforeDisplay=new Pose[BareHandJointFrame.JointCount];
        internal readonly Pose[] AfterDisplay=new Pose[BareHandJointFrame.JointCount];
        readonly Quaternion[] bend=new Quaternion[5];
        bool onDesk;
        internal Vector3 WristOffset => delta[Palm];
        internal float Before { get; private set; }
        internal float After { get; private set; }
        internal float MaxCorrection { get; private set; }
        internal void Prepare(Pose[] p, Vector3 dorsal, float width)
        {
            Array.Copy(p,BeforeDisplay,Math.Min(p.Length,BeforeDisplay.Length));
            Array.Clear(delta, 0, delta.Length);
            onDesk=false;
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

        // Solve on the display copy only. Sensor history stays untouched for the contact gate.
        internal void Constrain(TrackedTasks.TrackedDesk desk,Transform space)
        {
            onDesk=true;
            float lift=0;
            for(int i=0;i<segments.Length;i++)
            {
                var s=segments[i];
                if(s.finger!=Palm && i%3!=0) continue;
                var offset=s.finger==0?WristOffset:delta[s.finger];
                lift=Mathf.Max(lift,desk.TablePush(space.TransformPoint(s.a+offset),s.r));
                if(s.finger==Palm) lift=Mathf.Max(lift,desk.TablePush(space.TransformPoint(s.b+offset),s.r));
            }
            if(lift>0)
            {
                var shift=space.InverseTransformVector(Vector3.up*lift);
                for(int i=0;i<delta.Length;i++) delta[i]+=shift;
            }
            // Move the hand as a unit when the palm or a deeply compressed digit hits a vessel.
            // This display response cannot authorize the grip; only measured pads enter the FSM.
            foreach(var contact in desk.Objects)
            {
                if(contact.item!=desk.Suite.Cup && contact.item!=desk.Suite.Jug) continue;
                Vector3 shift=Vector3.zero;
                foreach(var s in segments)
                {
                    var p=space.TransformPoint(s.b+delta[s.finger]);
                    float gap=contact.Gap(p,s.r,out var normal);
                    float excess=-gap-(s.finger==Palm?0:MaxPadPush);
                    if(excess>shift.magnitude) shift=normal*excess;
                }
                if(shift.y<0) shift.y=0;
                var local=space.InverseTransformVector(shift);
                for(int i=0;i<delta.Length;i++) delta[i]+=local;
            }
            for(int f=0;f<5;f++)
            {
                var push=Vector3.zero;
                for(int k=0;k<3;k++)
                {
                    var s=segments[3*f+k];
                    var a=space.TransformPoint(s.a+delta[f]);
                    var b=space.TransformPoint(s.b+delta[f]);
                    foreach(var contact in desk.Objects)
                    {
                        var prop=contact.item;
                        float reach=prop.Size.magnitude*.5f+.08f;
                        if((prop.Position-b).sqrMagnitude>reach*reach) continue;
                        for(int j=0;j<3;j++)
                        {
                            var point=Vector3.Lerp(a,b,.5f*j)+push;
                            float gap=contact.Gap(point,s.r,out var n);
                            if(gap<0) push-=n*gap;
                        }
                    }
                }
                push=Vector3.ClampMagnitude(push,MaxPadPush);
                delta[f]+=space.InverseTransformVector(push);
                // Rotate around the base rather than moving the thumb out of the skin.
                // Other fingers flex independently when they reach the tabletop.
                var root=segments[3*f].a;
                var baseOffset=f==0?WristOffset:delta[f];
                var dir=segments[3*f+2].b-root;
                var q=f==0?Quaternion.FromToRotation(dir,dir+delta[f]-baseOffset):Quaternion.identity;
                var up=space.InverseTransformDirection(Vector3.up);
                for(int k=0;k<3;k++)
                {
                    var s=segments[3*f+k];
                    var v=q*(s.b-root);
                    float rise=desk.TablePush(space.TransformPoint(root+baseOffset+v),s.r);
                    if(rise<=0 || v.sqrMagnitude<1e-9f) continue;
                    var flat=Vector3.ProjectOnPlane(v,up).normalized;
                    if(flat.sqrMagnitude<.5f) flat=Vector3.ProjectOnPlane(dir,up).normalized;
                    if(flat.sqrMagnitude<.5f) flat=space.InverseTransformDirection(Vector3.forward);
                    float height=Mathf.Min(v.magnitude,Vector3.Dot(v,up)+rise);
                    var target=up*height+flat*Mathf.Sqrt(Mathf.Max(0,v.sqrMagnitude-height*height));
                    q=Quaternion.FromToRotation(v,target)*q;
                }
                if(f==0)
                {
                    // Enforce the contact normal at each point of the thumb, not just at its tip.
                    for(int pass=0;pass<3;pass++)
                    for(int k=0;k<3;k++)
                    {
                        var s=segments[k];
                        var v=q*(s.b-root);
                        foreach(var contact in desk.Objects)
                        {
                            var point=space.TransformPoint(root+baseOffset+v);
                            var gap=contact.Gap(point,s.r,out var normal);
                            if(gap>=0) continue;
                            var n=space.InverseTransformDirection(normal);
                            var tangent=Vector3.ProjectOnPlane(n,v);
                            if(tangent.sqrMagnitude<.001f) continue;
                            var correction=tangent*(-gap/tangent.sqrMagnitude);
                            if(Vector3.Dot(correction,up)<0 && desk.TablePush(point+space.TransformVector(correction),s.r)>0)
                                correction=Vector3.ProjectOnPlane(correction,up);
                            q=Quaternion.FromToRotation(v,v+correction)*q;
                            v=q*(s.b-root);
                        }
                    }
                }
                bend[f]=q;
            }
        }

        internal void Apply(Pose[] display)
        {
            for (int f = 0; f < 5; f++)
            {
                MaxCorrection = Mathf.Max(MaxCorrection, delta[f].magnitude);
                int first=2+f*5;
                Vector3 root=display[first].position;
                var rotation=onDesk?bend[f]:Quaternion.identity;
                var shift=onDesk && f==0?Vector3.zero:delta[f]-WristOffset;
                for (int k=first;k<first+4;k++)
                {
                    display[k].position=root+shift+rotation*(display[k].position-root);
                    display[k].rotation=rotation*display[k].rotation;
                }
            }
            Array.Copy(display,AfterDisplay,Math.Min(display.Length,AfterDisplay.Length));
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
