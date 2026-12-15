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
    }
}
