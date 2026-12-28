namespace Neuralife.Wheelchair
{
    public partial class WheelchairProfile
    {
        public float[] speedRatios, turnRatios;
        public float linearExponent, turnExponent, yawRampDeg;

        // Simulation-only defaults. No measured response or manufacturer limits are implied.
        public void SetPreviewDynamics()
        {
            gear = 5;
            speedRatios = new[] { .25f,.45f,.65f,.82f,1f };
            turnRatios = new[] { .40f,.55f,.70f,.85f,1f };
            forward = .60f; reverse = .30f; creep = .15f;
            acceleration = .50f; braking = .80f; yawDeg = 35; wheelLimit = .8f;
            deadzone = .12f; linearExponent = 1.35f; turnExponent = 1.20f;
            yawRampDeg = 175; // degrees per second squared
        }

        static bool Positive(float v) => v > 0 && v < float.PositiveInfinity;
        static bool ValidRatios(float[] ratios)
        {
            if (ratios == null || ratios.Length != 5) return false;
            float last = 0;
            foreach (float item in ratios)
            {
                if (!(item > 0 && item >= last && item <= 1)) return false;
                last = item;
            }
            return true;
        }

        public bool ValidDynamics => gear >= 1 && gear <= 5 && ValidRatios(speedRatios) &&
            ValidRatios(turnRatios) && deadzone >= 0 && deadzone < 1 && Positive(forward) &&
            Positive(reverse) && Positive(creep) && Positive(wheelLimit) && Positive(yawDeg) &&
            Positive(yawRampDeg) && Positive(linearExponent) && Positive(turnExponent) &&
            Positive(acceleration) && Positive(braking) && Positive(radius) && Positive(track) &&
            Positive(timeout);
    }
}
