using System;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    public enum GazeSource { OpenXREye, HeadDirection, SimulatedMouse }
    public enum ConfirmMode { Dwell, Pinch, BCI, NearPinch }

    public static class NearPinchGate
    {
        public const float Radius=.032f;
        public static string Check(string expected,string locked,string raw,Vector3 target,
            bool requireLeft,bool left,bool right,Vector3? midpoint)
        {
            if(left==right) return "ambiguous";
            if(requireLeft!=left) return "other_hand";
            if(expected==null || expected!=locked || expected!=raw) return "look_first";
            if(!midpoint.HasValue || !GazeFrame.Finite(midpoint.Value)) return "missing_pose";
            return Vector3.Distance(midpoint.Value,target)<=Radius?"aligned":"out_of_range";
        }
    }

    public readonly struct GazeFrame
    {
        public readonly double Time, InputTime;
        public readonly GazeSource Source;
        public readonly Ray Ray;
        public readonly Pose Head;
        public readonly bool Valid, HeadTracked;
        public readonly string Status;
        public GazeFrame(double time, GazeSource source, Ray ray, Pose head, bool valid, bool headTracked, string status,
            double inputTime=double.NaN)
        {
            Time = time; Source = source; Ray = ray; Head = head; HeadTracked = headTracked;
            Valid = valid && !double.IsNaN(time) && !double.IsInfinity(time) &&
                Finite(ray.origin) && Finite(ray.direction) && ray.direction.sqrMagnitude > .99f;
            InputTime = Valid ? inputTime : double.NaN;
            Status = valid && !Valid ? "Invalid ray" : status;
        }
        public static bool Finite(Vector3 value) => !float.IsNaN(value.sqrMagnitude) && !float.IsInfinity(value.sqrMagnitude);

        // OpenXR returns the combined pose in tracking space, not head-local coordinates.
        public static Ray ToWorld(Transform origin, Vector3 position, Quaternion rotation)
        {
            return Neuralife.GazeInput.OpenXRGaze.ToWorld(origin, position, rotation);
        }
    }

    // Never carry a confirmation across target, source, mode or session boundaries.
    public sealed class GazeSelection
    {
        public string Target { get; private set; }
        public double Seconds { get; private set; }
        public bool Confirmed { get; private set; }
        public double Entered { get; private set; }
        double previous = double.NaN, lastGood = double.NaN;
        double lastInput = double.NaN, renderStart, inputStart, priorSeconds;
        GazeSource source;
        ConfirmMode mode;
        bool continuous;
        public void Reset()
        {
            ClearTarget();
            previous = lastInput = double.NaN;
        }

        void ClearTarget()
        {
            Target = null; Confirmed = continuous = false;
            Seconds = Entered = 0;
            lastGood = double.NaN;
        }

        public bool Step(GazeFrame frame, string hit, ConfirmMode method, float dwellSeconds, bool risingEdge)
        {
            var t = frame.Time;
            if (double.IsNaN(t) || double.IsInfinity(t) || t <= previous) return false;
            if (source != frame.Source || mode != method) Reset();
            mode = method; source = frame.Source;
            previous = t;
            if (t - lastGood > .25) ClearTarget();
            if (!frame.Valid) { continuous = false; return false; }

            // Render frames can reuse the same OpenXR sample. Only integrate between
            // distinct observations, bounded by both elapsed clocks.
            double dt = t - lastGood;
            double input = t;
            if (source == GazeSource.OpenXREye)
            {
                double stamp = frame.InputTime;
                if (double.IsInfinity(stamp) || stamp < lastInput ||
                    (double.IsNaN(stamp) && !double.IsNaN(lastInput)))
                {
                    ClearTarget();
                    return false;
                }
                if (stamp == lastInput)
                {
                    if (hit != Target) ClearTarget();
                    return false;
                }
                if (!double.IsNaN(stamp))
                {
                    double gap = stamp - lastInput;
                    if (gap > .25 || (double.IsNaN(lastInput) && continuous)) ClearTarget();
                    if (gap > .15) continuous = false;
                    input = stamp;
                    lastInput = stamp;
                }
            }
            lastGood = t;
            bool same = hit == Target && !string.IsNullOrEmpty(hit);
            if (!same) { Target = hit; Seconds = 0; Confirmed = false; Entered = t; }
            bool canConfirm = same && continuous && dt <= .15;
            if (!canConfirm)
            {
                priorSeconds = Seconds;
                renderStart = t;
                inputStart = input;
            }
            else Seconds = priorSeconds + Math.Min(t - renderStart, input - inputStart);
            continuous = true;
            if (Confirmed || !canConfirm) return false;
            if (method == ConfirmMode.Dwell ? !(Seconds >= Mathf.Max(.1f, dwellSeconds)) : !risingEdge)
                return false;
            return Confirmed = true;
        }
    }

    public sealed class PinchEdge
    {
        bool armed;
        public bool Read(bool tracked, float distanceM)
        {
            if (!tracked || !(distanceM >= 0 && distanceM < .3f)) { armed = false; return false; }
            if (distanceM >= .034f) armed = true;
            if (!armed || distanceM > .020f) return false;
            armed = false;
            return true;
        }
    }
}
