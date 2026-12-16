using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public static class EegHandMapper
    {
        // The three class endpoints are display settings. Confidence is logged only.
        public static void Map(EegDecision current, float[] open, float[] fist,
            float[] baseline, float[] target, float openGrip = 0f,
            float restGrip = 0.5f, float closeGrip = 1f)
        {
            if (open?.Length != 20 || fist?.Length != 20 ||
                baseline?.Length != 20 || target?.Length != 20)
                throw new ArgumentException("EEG requires four 20-channel pose buffers.");

            float grip;
            switch (current?.Action)
            {
                case null:  // NO_DATA
                case "rest":
                case "left":
                    Array.Copy(baseline, target, 20);
                    return;
                case "right":
                case "both": grip = 1f; break;
                case "OPEN": grip = openGrip; break;
                case "REST": grip = restGrip; break;
                case "CLOSE": grip = closeGrip; break;
                case "GRIP": grip = (float)current.Grip; break;
                case "FINGERS":
                    MapFingers(current.Fingers, open, fist, target);
                    return;
                default: throw new ArgumentException("Unknown EEG prediction.");
            }
            if (!(grip >= 0f && grip <= 1f))
                throw new ArgumentOutOfRangeException(nameof(grip));
            if (grip == 0f || grip == 1f)
            {
                Array.Copy(grip == 0f ? open : fist, target, 20);
                return;
            }
            for (int i = 0; i < 20; i++)
                target[i] = Mathf.Lerp(open[i], fist[i], grip);
        }

        static void MapFingers(double[] fingers, float[] open, float[] fist, float[] target)
        {
            // Validate the entire array before writing, even if a caller has
            // mutated a previously valid recording after it was loaded.
            if (fingers?.Length != 5)
                throw new ArgumentException("Expected five finger values.", nameof(fingers));
            foreach (double value in fingers)
                if (!(value >= 0 && value <= 1))
                    throw new ArgumentOutOfRangeException(nameof(fingers));

            for (int digit = 0; digit < 5; digit++)
            {
                int start = digit * 4;
                float amount = (float)fingers[digit];
                for (int channel = start; channel < start + 3; channel++)
                    target[channel] = amount == 1f ? fist[channel] :
                        Mathf.Lerp(open[channel], fist[channel], amount);
                // Opposition and spread are derived from the open hand profile.
                target[start + 3] = open[start + 3];
            }
        }
    }
}
