using System;
using System.Numerics;

namespace Neuralife.VirtualHand
{
    // Meter-space calculation only. Arguments are copies of four rendered
    // centreline points. There is no interface to XR, physics or ownership.
    internal static class CrossPalmArc
    {
        internal struct Turn
        {
            public Vector3 Axis;
            public float Degrees;
            public Quaternion Rotation => Degrees==0 ? Quaternion.Identity :
                Quaternion.CreateFromAxisAngle(Axis, Degrees*((float)Math.PI/180f));
        }

        internal static bool Continuous(long sample, long previous, double dt) =>
            sample==previous+1 && dt>0 && dt<.075;

        // The nearest of three line segments, with each endpoint clamped.
        static void Segment(Vector3 a, Vector3 b, Vector3 centre, ref float best, ref Vector3 point)
        {
            Vector3 edge=b-a;
            float n=edge.LengthSquared();
            float t=n>1e-12f ? Math.Max(0, Math.Min(1, Vector3.Dot(centre-a,edge)/n)) : 0;
            Vector3 p=a+t*edge;
            float d=Vector3.DistanceSquared(p,centre);
            if(d<best) { best=d; point=p; }
        }

        internal static float Gap(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                                  Vector3 palm, float totalRadius, out Vector3 point)
        {
            float best=float.PositiveInfinity;
            point=default;
            Segment(a,b,palm,ref best,ref point);
            Segment(b,c,palm,ref best,ref point);
            Segment(c,d,palm,ref best,ref point);
            return (float)Math.Sqrt(best)-totalRadius;
        }

        // Search both directions around the knuckle. No solution is possible
        // when the knuckle itself overlaps; keep the best residual in that case.
        internal static Turn Solve(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 palm,
                                   float radius, Turn prior, double dt, out float depth)
        {
            float start=Gap(a,b,c,d,palm,radius,out var point);
            depth=Math.Max(0,-start);
            float Test(Turn candidate)
            {
                var q=candidate.Rotation;
                return Gap(a,a+Vector3.Transform(b-a,q),a+Vector3.Transform(c-a,q),
                    a+Vector3.Transform(d-a,q),palm,radius,out _);
            }
            if(prior.Degrees!=0 && dt>=0 && dt<.075)
            {
                prior.Degrees*=(float)Math.Exp(-dt/.060);
                if(Math.Abs(prior.Degrees)>.01f && Test(prior)>=0) return prior;
            }
            if(start>=0) return default;
            Vector3 axis=Vector3.Cross(point-a,point-palm);
            if(axis.LengthSquared()<1e-18f)
            {
                var edge=b-a;
                if(edge.LengthSquared()<1e-12f) return default;
                var v=Vector3.Abs(edge);
                var basis=v.X<=v.Y && v.X<=v.Z ? Vector3.UnitX :
                          v.Y<=v.Z ? Vector3.UnitY : Vector3.UnitZ;
                axis=Vector3.Cross(edge,basis);
            }
            var turn=new Turn{Axis=Vector3.Normalize(axis)};
            Turn best=default;
            float maximum=start;
            for(int i=1;i<=35;i++)
            for(int sign=1;sign>=-1;sign-=2)
            {
                turn.Degrees=i*sign;
                float gap=Test(turn);
                if(gap>=0) return turn;
                if(gap>maximum+1e-7f) { best=turn; maximum=gap; }
            }
            return best;
        }
    }
}
