using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Neuralife.EyeTracking.PlayTests")]

namespace Neuralife.EyeTracking
{
    // A readiness check, not an eye calibration or a recorded experimental trial.
    internal sealed class VrEyeCheck
    {
        static readonly Vector2[] Points = { Vector2.zero, new Vector2(-220,85), new Vector2(220,-85) };
        public int Index { get; private set; }
        public bool Active => Index < Points.Length;
        public Vector2 Point => Points[Index];
        public float Progress => Mathf.Clamp01((float)(held/.45));
        double held, previous = double.NaN;

        public void Interrupt() { previous=double.NaN; held=0; }

        public bool Observe(GazeFrame frame, Vector3 target)
        {
            if (!Active) return false;
            var toPoint = target-frame.Ray.origin;
            if (frame.Source!=GazeSource.OpenXREye || !frame.Valid || !frame.HeadTracked ||
                !GazeFrame.Finite(toPoint) || toPoint.sqrMagnitude<.001f ||
                Vector3.Angle(frame.Ray.direction,toPoint)>3f ||
                double.IsNaN(frame.InputTime) || double.IsInfinity(frame.InputTime))
            { Interrupt(); return false; }

            // Count new OpenXR samples, never repeated renders of one pose.
            double dt=frame.InputTime-previous;
            previous=frame.InputTime;
            held=dt>=0 && dt<=.15 ? held+dt : 0;
            if (held<.45) return false;
            Index++;
            Interrupt();
            return true;
        }
    }

    internal sealed class VrMenuHold
    {
        const double Duration=1.2;
        EyeLabBoard.Item target;
        bool head, fired;
        double since, last;
        public float Progress { get; private set; }

        public void Clear() { target=null; Progress=0; }

        // Explicit button and dwell share one latch. Leave the control to arm it again.
        public bool Step(EyeLabBoard.Item item, bool byHead, double now, bool pressed)
        {
            if (item==null || item.Press==null) { Clear(); return false; }
            if (target!=item)
            {
                target=item;
                fired=false;
                since=now;
            }
            if (head!=byHead || now<last || now-last>.15) since=now;
            head=byHead;
            last=now;
            Progress=fired ? 0 : Mathf.Clamp01((float)((now-since)/Duration));
            if (!pressed && (fired || now-since<Duration)) return false;
            fired=true;
            Progress=0;
            return true;
        }
    }
}
