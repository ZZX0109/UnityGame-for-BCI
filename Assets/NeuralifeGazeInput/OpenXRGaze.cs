using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace Neuralife.GazeInput
{
    // Single read-only path for Eye Lab and indoor driving. No camera, permission request or XR startup here.
    public static class OpenXRGaze
    {
        public const string Permission = "com.picovr.permission.EYE_TRACKING";
        public static bool Extension => XRSettings.isDeviceActive &&
            OpenXRRuntime.IsExtensionEnabled(EyeGazeInteraction.extensionString);
        public static bool Authorized
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return UnityEngine.Android.Permission.HasUserAuthorizedPermission(Permission);
#else
                return true;
#endif
            }
        }

        public static bool PoseValid(Vector3 position, Quaternion rotation)
        {
            float norm = Quaternion.Dot(rotation, rotation);
            return position.sqrMagnitude < float.PositiveInfinity && norm > .98f && norm < 1.02f;
        }

        public static Ray ToWorld(Transform origin, Vector3 position, Quaternion rotation)
        {
            var d = rotation * Vector3.forward;
            return origin ? new Ray(origin.TransformPoint(position), origin.TransformDirection(d)) : new Ray(position,d);
        }

        public static string Read(bool permission, bool extension, bool headTracked, Transform origin,
            out bool available, out Ray ray, out double stamp)
        {
            ray = default;
            stamp = double.NaN;
            var eye = InputSystem.GetDevice<EyeGazeInteraction.EyeGazeDevice>();
            available = eye != null && eye.added && eye.enabled;
            if (!permission) return "Eye access required";
            if (!extension) return "Eye extension inactive";
            if (!available) return "No eye device";
            if (!headTracked) return "Head tracking lost";
            double updated = eye.lastUpdateTime;
            if (double.IsNaN(updated) || double.IsInfinity(updated)) return "Missing eye input time";
            double age = InputState.currentTime - updated;
            if (!(age >= -.02 && age <= .15)) return "Stale eye pose";
            var pose = eye.pose.ReadValue();
            const InputTrackingState both = InputTrackingState.Position | InputTrackingState.Rotation;
            if (!pose.isTracked || (pose.trackingState & both) != both || !PoseValid(pose.position, pose.rotation))
                return "Eye tracking lost";
            ray = ToWorld(origin, pose.position, pose.rotation);
            stamp = updated;
            return null;
        }
    }
}
