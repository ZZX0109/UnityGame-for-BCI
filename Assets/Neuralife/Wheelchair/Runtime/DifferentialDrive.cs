using UnityEngine;

namespace Neuralife.Wheelchair
{
    [System.Serializable]
    public class WheelchairProfile
    {
        public float track = .54f, radius = .16f, width = .68f, length = 1.10f;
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
            if (!valid || !(dt > 0 && dt <= float.MaxValue) || !(age >= 0 && age <= p.timeout) || !(raw.sqrMagnitude <= 2.01f))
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
            float target = Scale(raw.y) * (slow ? p.creep : raw.y < 0 ? p.reverse : p.forward);
            bool reversing = Speed * target < 0;
            float rate = reversing || Mathf.Abs(target) < Mathf.Abs(Speed) ? p.braking : p.acceleration;
            Speed = Mathf.MoveTowards(Speed, reversing ? 0 : target, rate * dt);
            Omega = -Scale(raw.x) * p.yawDeg * Mathf.Deg2Rad * (slow ? .5f : 1);
            float factor = Mathf.Max(1, (Mathf.Abs(Speed) + Mathf.Abs(Omega) * p.track / 2) / p.wheelLimit);
            Speed /= factor;
            Omega /= factor;
        }
    }
}
