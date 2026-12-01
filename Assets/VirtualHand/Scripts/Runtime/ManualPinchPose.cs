using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Demo-only pinch preset for the native Elena hand.
    ///
    /// The imported demo hand applies the runtime HandProportions asset before
    /// the native clip profile is sampled.  That makes the shared/native pinch
    /// sample stop just short of a facing thumb patch.  These eight values were
    /// fitted against the actual weighted skinned mesh with that asset enabled;
    /// the remaining controls stay on the driver's authored pinch sample.
    ///
    /// This helper is intentionally separate from PoseLibrary.PinchPose so
    /// replay, gesture, and integration paths retain their existing contract.
    /// </summary>
    public static class ManualPinchPose
    {
        // Controls 0..7: thumb CMC/MCP/IP/opposition, then index MCP/PIP/DIP/spread.
        // Measured on the saved Demo scene (native Elena profile + HandProportions).
        static readonly float[] NativeDemoContact =
        {
            0.957f, 0.188f, 0.171f, 0.908f,
            0.861f, 0.617f, 0.515f, 0.213f,
        };

        public static float[] Build(HandRigDriver driver)
        {
            var pose = PoseLibrary.PinchPose(driver);
            if (pose == null || pose.Length != 20)
                pose = PoseLibrary.Pinch();
            else
                pose = (float[])pose.Clone();

            for (int i = 0; i < NativeDemoContact.Length; i++)
                pose[i] = NativeDemoContact[i];
            return pose;
        }
    }
}
