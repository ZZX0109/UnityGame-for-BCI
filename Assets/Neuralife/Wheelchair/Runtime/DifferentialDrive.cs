using UnityEngine;
using Neuralife.Mobility;

namespace Neuralife.Wheelchair
{
    [System.Serializable]
    public partial class WheelchairProfile
    {
        public float track = .54f, radius = .16f, width = ChairFootprint.OrbitWidth, length = ChairFootprint.OrbitLength;
        public float forward = .6f, reverse = .3f, creep = .15f, yawDeg = 35f;
        public float acceleration = .5f, braking = .8f, wheelLimit = .8f;
        public float deadzone = .12f, timeout = .2f, sweepResolution = .005f;
        public float seatHeight = .49f, eyeHeight = 1.168f, tableHeight = .76f;
    }

    public sealed class DifferentialDrive
    {
        readonly WheelchairProfile profile;
        public bool Authorized { get; private set; }
        public float Speed { get; private set; }
        public float Omega { get; private set; } // left positive, radians/s

        public DifferentialDrive(WheelchairProfile profile) => this.profile = profile;
        public static Vector2 Wheels(float v, float omega, float track)
            => new Vector2(v - omega * track / 2, v + omega * track / 2);

        public void Stop()
        {
            Authorized = false;
            Block();
        }

        public void Block() => Speed = Omega = 0;

        public void Tick(Vector2 raw, bool valid, double age, bool confirm, bool slow, float dt)
        {
            var p = profile;
            if (!valid || !(age >= 0 && age <= p.timeout) || !(raw.sqrMagnitude <= 2.01f) ||
                (p.IsE50 && (!p.ValidDynamics || Mathf.Abs(raw.x)>1 || Mathf.Abs(raw.y)>1 ||
                    !(dt > 0 && dt < float.PositiveInfinity))))
            {
                Stop();
                return;
            }
            if (!Authorized)
            {
                Authorized = confirm && raw.magnitude <= p.deadzone;
                return;
            }
            float Scale(float x) => Mathf.Sign(x) * Mathf.InverseLerp(p.deadzone, 1, Mathf.Abs(x));
            float linear = Scale(raw.y), steer = Scale(raw.x);
            float speedCap = slow ? p.creep : raw.y < 0 ? p.reverse : p.forward;
            float turnCap = p.yawDeg * (slow ? .5f : 1);
            if (p.IsE50)
            {
                // A training crawl is an additional limit, never an increase over the selected gear.
                float cap = (raw.y < 0 ? p.reverse : p.forward) * p.speedRatios[p.gear-1];
                speedCap = slow ? Mathf.Min(cap,p.creep) : cap;
                turnCap *= p.turnRatios[p.gear-1];
                linear = Mathf.Sign(linear)*Mathf.Pow(Mathf.Abs(linear),p.linearExponent);
                steer = Mathf.Sign(steer)*Mathf.Pow(Mathf.Abs(steer),p.turnExponent);
            }
            float target = linear * speedCap;
            bool reversing = Speed * target < 0;
            float rate = reversing || Mathf.Abs(target) < Mathf.Abs(Speed) ? p.braking : p.acceleration;
            Speed = Mathf.MoveTowards(Speed, reversing ? 0 : target, rate * dt);
            // Keep Orbit's exact order of operations for archived floating point replays.
            if (p.IsE50)
                Omega = Mathf.MoveTowards(Omega,-steer*turnCap*Mathf.Deg2Rad,p.yawRampDeg*Mathf.Deg2Rad*dt);
            else
                Omega = -steer * p.yawDeg * Mathf.Deg2Rad * (slow ? .5f : 1);
            float factor = Mathf.Max(1, (Mathf.Abs(Speed) + Mathf.Abs(Omega) * p.track / 2) / p.wheelLimit);
            Speed /= factor;
            Omega /= factor;
        }
    }
}
