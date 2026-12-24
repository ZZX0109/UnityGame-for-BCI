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

        // Only called AFTER raw contact sampling, joint ownership and anchor updates.
        // Move palm and wrist together, then project each finger chain independently.
        internal bool Constrain(DailySurfaces surfaces, Transform space, Vector3 elbow)
        {
            Vector3 wrist = original[0].position;
            Vector3 palm = space.TransformPoint((segments[15].a+segments[18].b)*.5f);
            Vector3 axis = (elbow-wrist).normalized;
            Vector3 shift = Vector3.zero;
            Vector3 Probe(Vector3 point, float radius) => space.InverseTransformVector(
                surfaces.Push(space.TransformPoint(point),radius,palm));
            void Check(ref Vector3 best, Vector3 candidate)
            {
                if (candidate.sqrMagnitude > best.sqrMagnitude) best = candidate;
            }
            for (int pass=0;pass<3;pass++)
            {
                var at = wrist+WristOffset+shift;
                var push = Probe(at,.023f);
                Check(ref push,Probe(at+axis*.031f,.024f));
                Check(ref push,Probe(at+axis*.056f,.018f));
                for (int i=15;i<19;i++)
                {
                    var s = segments[i];
                    Check(ref push,Probe(s.a+WristOffset+shift,s.r));
                    Check(ref push,Probe(s.b+WristOffset+shift,s.r));
                    Check(ref push,Probe((s.a+s.b)*.5f+WristOffset+shift,s.r));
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
                        Check(ref push,Probe(s.b+delta[f],s.r));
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
