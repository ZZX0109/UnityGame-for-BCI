using System;

namespace Neuralife.VirtualHand.TrackedTasks
{
    // Geometry in metres in the vessel's local frame. No Unity or device dependency.
    // These predicates may keep an existing owner in unscored recovery, never create one.
    internal static class CupGuard
    {
        internal const double RecoverySeconds = .065;
        internal const double InputSeconds = .045;
        internal const float OpenTravel = .008f;
        internal const float NearLimit = .006f;
        internal const float Exit = .0025f;

        internal static bool Recent(double sample, double now) =>
            sample >= 0 && now >= sample && now < sample + InputSeconds;

        internal static bool Expired(double start, double now) =>
            start >= 0 && !(now >= start && now < start + RecoverySeconds);

        // A drop of the joint-update flag is recoverable only for a retained,
        // complete frame. Input loss, changed origin and stale frames use -1.
        internal static bool CanSuspend(bool guarded, bool owner, bool available, double weakSince,
            double missedAt, double gapAt, double now) =>
            guarded && owner && available && !Expired(weakSince,now) &&
            Recent(gapAt,now) && (missedAt < 0 || gapAt == missedAt);

        internal static bool Opened(float span, float previous) => span > previous + OpenTravel;

        // First test reproduces the existing near-pair gate. A weak *new* pair may
        // not rescue the owner in the candidate. Keep only measured previous pairs.
        internal static bool NearPair(bool guarded, int previous, int pair, float a, float b,
            float opposition, float wallA, float wallB)
        {
            if (!(opposition <= -.4f && a <= NearLimit && b <= NearLimit)) return false;
            if (!guarded) return (previous & pair) != 0 && Math.Min(a,b) <= Exit;
            if ((previous & pair) != pair || (pair & 1) == 0 || !(wallA > .5f && wallB > .5f))
                return false;
            if (Math.Min(a,b) <= Exit) return true;
            // Both pads just outside the Schmitt band. Do not apply pressure,
            // synthesize contact, or carry a hand that is actually opening.
            return a + b <= .006f && opposition <= -.7f && wallA >= .85f && wallB >= .85f;
        }

        // Closest radial point on the part of a chord within the cylinder height.
        // A vertical chord has constant radius. Check its interior as well.
        internal static bool ClosestSide(float ax,float ay,float az,float bx,float by,float bz,
            float half, out float t)
        {
            float low=0, high=1, dy=by-ay;
            t=0;
            if (Math.Abs(dy)<1e-7f)
            {
                if (Math.Abs(ay)>half) return false;
            }
            else
            {
                float a=(-half-ay)/dy, b=(half-ay)/dy;
                low=Math.Max(low,Math.Min(a,b));
                high=Math.Min(high,Math.Max(a,b));
                if (low>high) return false;
            }
            float dx=bx-ax, dz=bz-az, length2=dx*dx+dz*dz;
            t=length2<1e-12f ? (low+high)*.5f :
                Math.Max(low,Math.Min(high,-(ax*dx+az*dz)/length2));
            return true;
        }

        // The legacy exterior-to-exterior sweep misses a jump starting or
        // ending inside a compressed wall. Reject a chord crossing the central
        // core, even then. Motion over the rim and along one side remains free.
        internal static bool CrossedCore(float ax,float ay,float az,float bx,float by,float bz,
            float radius,float half)
        {
            if (ax*bx+az*bz>=0 || !ClosestSide(ax,ay,az,bx,by,bz,half-.003f,out float t))
                return false;
            float x=ax+(bx-ax)*t, z=az+(bz-az)*t;
            return x*x+z*z < .25f*radius*radius;
        }

        // Increase the resolution on long display phalanges only. The upper
        // bound keeps the solver cost finite even on implausible sensor input.
        internal static int Subdivisions(float length) =>
            Math.Min(16, Math.Max(4, (int)Math.Ceiling(length/.004f)));
    }
}
